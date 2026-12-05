using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

public sealed record IssuedEnrollmentToken(Guid Id, string Token, DateTimeOffset ExpiresAt);

/// <summary>One-time enrollment tokens and the registration that consumes them.</summary>
public sealed class AgentEnrollmentService(NexusDbContext db, AuditService audit, AgentCredentialService credentials, TimeProvider clock)
{
    public async Task<(IssuedEnrollmentToken? Token, ServiceError? Error)> CreateTokenAsync(
        string? description, int validHours, Guid? deviceId, string createdBy, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(description) || description.Length > 200 || validHours is < 1 or > 168)
            return (null, ServiceError.Invalid("A description (max 200) and validHours between 1 and 168 are required."));
        if (deviceId is { } id && !await db.Devices.AnyAsync(x => x.Id == id, ct))
            return (null, ServiceError.Invalid("The device does not exist."));

        var secret = Secrets.Generate();
        var now = clock.GetUtcNow();
        var token = new EnrollmentToken
        {
            TokenHash = Secrets.Hash(secret), Description = description, CreatedAt = now,
            ExpiresAt = now.AddHours(validHours), DeviceId = deviceId, CreatedBy = createdBy,
        };
        db.EnrollmentTokens.Add(token);
        audit.Add("agent.enrollment_token_created", "enrollment_token", token.Id, token.Description);
        await db.SaveChangesAsync(ct);
        // The only time the token value is ever returned.
        return (new IssuedEnrollmentToken(token.Id, secret, token.ExpiresAt), null);
    }

    /// <summary>
    /// A token for the agent on the server's own computer, requested by the standalone launcher. A device left by an
    /// earlier agent is reused so its history continues. While an agent of this computer has not been revoked, no token
    /// is issued: replacing it is the administrator's decision, and two agents would report the computer twice.
    /// </summary>
    public async Task<(IssuedEnrollmentToken? Token, ServiceError? Error)> CreateLocalTokenAsync(
        string hostname, string platform, CancellationToken ct)
    {
        var name = StorageText.Truncate(hostname, 255).ToLowerInvariant();
        var devices = await db.Devices.AsNoTracking()
            .Where(d => d.Platform == platform && d.Hostname != null && d.Hostname.ToLower() == name)
            .OrderByDescending(d => d.CreatedAt).Select(d => d.Id).ToListAsync(ct);
        if (await db.Agents.AnyAsync(a => devices.Contains(a.DeviceId) && a.RevokedAt == null, ct))
            return (null, ServiceError.Conflict("This computer already has an agent that has not been revoked."));

        return await CreateTokenAsync("Standalone: this computer", 1, devices.Count > 0 ? devices[0] : null,
            "standalone-launcher", ct);
    }

    public async Task<(RegisterResponse? Response, ServiceError? Error)> RegisterAsync(
        RegisterRequest request, string? certificateThumbprint, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.EnrollmentToken) || string.IsNullOrWhiteSpace(request.Hostname)
            || request.Platform is not ("windows" or "linux"))
            return (null, ServiceError.Invalid("An enrollment token, hostname and platform (windows or linux) are required."));

        var now = clock.GetUtcNow();
        // Returning without committing rolls back, so a refused registration does not use up the token.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var token = await ClaimTokenAsync(request.EnrollmentToken, now, ct);
        if (token is null)
        {
            await transaction.RollbackAsync(ct);
            await audit.WriteAsync("agent.register", "agent",
                detail: $"rejected token from host {StorageText.Truncate(request.Hostname, 100)}", success: false, actor: "anonymous");
            return (null, ServiceError.Unauthorized("The enrollment token is invalid, expired or already used."));
        }

        var (device, error) = await ResolveDeviceAsync(token, request, now, ct);
        if (device is null) return (null, error);
        Describe(device, request);

        var agent = new MonitoringAgent
        {
            DeviceId = device.Id, Platform = request.Platform, Version = StorageText.Truncate(request.AgentVersion, 64),
            RegisteredAt = now, CertificateThumbprint = certificateThumbprint,
        };
        db.Agents.Add(agent);
        await db.SaveChangesAsync(ct);
        var secret = credentials.Issue(agent.Id);
        await db.EnrollmentTokens.Where(t => t.Id == token.Id).ExecuteUpdateAsync(u => u.SetProperty(t => t.UsedByAgentId, agent.Id), ct);
        audit.Add("agent.register", "agent", agent.Id, $"{request.Hostname} ({request.Platform})", actor: $"enrollment:{token.Description}");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (new RegisterResponse(agent.Id, device.Id, secret), null);
    }

    /// <summary>The conditional update makes a token single-use even under concurrent requests.</summary>
    private async Task<EnrollmentToken?> ClaimTokenAsync(string value, DateTimeOffset now, CancellationToken ct)
    {
        var hash = Secrets.Hash(value.Trim());
        var claimed = await db.EnrollmentTokens.Where(t => t.TokenHash == hash && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UsedAt, now), ct);
        return claimed == 1 ? await db.EnrollmentTokens.AsNoTracking().FirstAsync(t => t.TokenHash == hash, ct) : null;
    }

    private async Task<(MonitoredDevice? Device, ServiceError? Error)> ResolveDeviceAsync(
        EnrollmentToken token, RegisterRequest request, DateTimeOffset now, CancellationToken ct)
    {
        if (token.DeviceId is not { } bound)
        {
            var created = new MonitoredDevice { Name = StorageText.Truncate(request.Hostname, 200), Type = DeviceType.Server, CreatedAt = now };
            db.Devices.Add(created);
            return (created, null);
        }

        var device = await db.Devices.FirstOrDefaultAsync(d => d.Id == bound, ct);
        if (device is null) return (null, ServiceError.Conflict("The device bound to this token no longer exists."));
        if (await db.Agents.AnyAsync(a => a.DeviceId == bound && a.RevokedAt == null, ct))
            return (null, ServiceError.Conflict("That device already has an active agent. Revoke it first."));
        return (device, null);
    }

    private static void Describe(MonitoredDevice device, RegisterRequest request)
    {
        device.Hostname = StorageText.Truncate(request.Hostname, 255);
        device.Platform = request.Platform;
        device.OsDescription = StorageText.Truncate(request.OsDescription, 400);
        device.IpAddresses = StorageText.Truncate(string.Join(", ", AgentPayload.Present(request.IpAddresses) ?? []), 1000);
    }
}
