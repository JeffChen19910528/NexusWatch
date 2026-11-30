using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

public sealed record HypervisorRequest(
    Guid DeviceId, string Name, string Endpoint, string Username, string? Password, string? CertificateThumbprint,
    int IntervalSeconds, bool Enabled);

/// <summary>Hypervisor connections that the server polls itself.</summary>
public sealed class HypervisorConfigurationService(
    NexusDbContext db, SecretProtector protector, SeriesRetirementService retirement, AuditService audit)
{
    private const string Provider = "vsphere";

    public async Task<(Guid Id, ServiceError? Error)> CreateAsync(HypervisorRequest r, CancellationToken ct)
    {
        var item = new Hypervisor();
        if (await ApplyAsync(item, r, ct) is { } error) return (default, error);
        if (await db.Hypervisors.AnyAsync(h => h.DeviceId == r.DeviceId && h.Provider == Provider && h.Name == r.Name, ct))
            return (default, ServiceError.Conflict("This connection already exists."));
        db.Hypervisors.Add(item);
        audit.Add("hypervisor.create", "hypervisor", item.Id, $"{item.Name} {item.Endpoint}");
        await db.SaveChangesAsync(ct);
        return (item.Id, null);
    }

    public async Task<ServiceError?> UpdateAsync(Guid id, HypervisorRequest r, CancellationToken ct)
    {
        var item = await db.Hypervisors.FindAsync([id], ct);
        if (item is null) return ServiceError.NotFound;
        if (item.Endpoint is null) return ServiceError.Conflict("Agent-reported hypervisors are configured on the agent.");
        if (await ApplyAsync(item, r, ct) is { } error) return error;
        audit.Add("hypervisor.update", "hypervisor", id, $"{item.Name} {item.Endpoint}");
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<ServiceError?> DeleteAsync(Guid id, CancellationToken ct)
    {
        var item = await db.Hypervisors.FindAsync([id], ct);
        if (item is null) return ServiceError.NotFound;
        await retirement.RetireAsync(item.DeviceId, "hypervisor.", SeriesKeys.Hypervisor(item.Name), ct);
        await retirement.RetireAsync(item.DeviceId, "vm.", null, ct);
        db.Hypervisors.Remove(item);
        audit.Add("hypervisor.delete", "hypervisor", id, item.Name);
        await db.SaveChangesAsync(ct);
        return null;
    }

    private async Task<ServiceError?> ApplyAsync(Hypervisor h, HypervisorRequest r, CancellationToken ct)
    {
        if (!await db.Devices.AnyAsync(d => d.Id == r.DeviceId, ct)) return ServiceError.Invalid("The device does not exist.");
        // A stored password must never be sent to a different endpoint than the one it was entered for.
        if (h.Endpoint is not null && h.Endpoint != r.Endpoint && string.IsNullOrEmpty(r.Password))
            return ServiceError.Invalid("Enter the password again when changing the endpoint.");
        h.DeviceId = r.DeviceId; h.Provider = Provider; h.Name = r.Name; h.Endpoint = r.Endpoint; h.Username = r.Username;
        h.ProtectedPassword = protector.Protect(r.Password, h.ProtectedPassword);
        h.CertificateThumbprint = string.IsNullOrWhiteSpace(r.CertificateThumbprint) ? null : r.CertificateThumbprint.Trim();
        h.IntervalSeconds = r.IntervalSeconds; h.Enabled = r.Enabled; h.CollectedAt = null;
        return h.ProtectedPassword is null ? ServiceError.Invalid("A password is required.") : null;
    }
}
