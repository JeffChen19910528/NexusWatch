using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Security;

/// <summary>"Authorization: NexusAgent {agentId}.{secret}". Agent identities carry no user permissions.</summary>
public sealed class AgentAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    NexusDbContext db, TimeProvider clock) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string AgentIdClaim = "agent_id";
    public const string DeviceIdClaim = "device_id";
    public const string CredentialIdClaim = "credential_id";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(AgentAuth.Scheme + " ", StringComparison.Ordinal)) return AuthenticateResult.NoResult();

        var parts = header[(AgentAuth.Scheme.Length + 1)..].Split('.', 2);
        if (parts.Length != 2 || !Guid.TryParse(parts[0], out var agentId)) return AuthenticateResult.Fail("Malformed agent credential.");

        var hash = Secrets.Hash(parts[1]);
        var match = await (
            from c in db.AgentCredentials
            join a in db.Agents on c.AgentId equals a.Id
            where c.SecretHash == hash && a.Id == agentId && c.RevokedAt == null && a.RevokedAt == null
            select new { Credential = c, Agent = a }).FirstOrDefaultAsync(Context.RequestAborted);
        if (match is null) return AuthenticateResult.Fail("Unknown or revoked agent credential.");

        if (match.Agent.CertificateThumbprint is { } pinned)
        {
            var certificate = await Context.Connection.GetClientCertificateAsync(Context.RequestAborted);
            if (certificate is null || !certificate.GetCertHashString(HashAlgorithmName.SHA256).Equals(pinned, StringComparison.OrdinalIgnoreCase))
                return AuthenticateResult.Fail("The client certificate bound to this agent was not presented.");
        }

        if (match.Credential.FirstUsedAt is null)
        {
            // Second phase of rotation: the new secret demonstrably arrived, so retire the older ones.
            var now = clock.GetUtcNow();
            match.Credential.FirstUsedAt = now;
            var superseded = await db.AgentCredentials
                .Where(c => c.AgentId == agentId && c.Id != match.Credential.Id && c.RevokedAt == null && c.CreatedAt <= match.Credential.CreatedAt)
                .ToListAsync(Context.RequestAborted);
            foreach (var old in superseded) old.RevokedAt = now;
            if (superseded.Count > 0) match.Agent.RotationRequested = false;
            await db.SaveChangesAsync(Context.RequestAborted);
        }

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, $"agent:{agentId}"),
            new Claim(AgentIdClaim, agentId.ToString()),
            new Claim(DeviceIdClaim, match.Agent.DeviceId.ToString()),
            new Claim(CredentialIdClaim, match.Credential.Id.ToString()),
        ], Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}
