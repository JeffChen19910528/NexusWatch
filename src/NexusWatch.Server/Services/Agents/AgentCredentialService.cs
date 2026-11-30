using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

/// <summary>Per-agent secrets. Only hashes are stored.</summary>
public sealed class AgentCredentialService(NexusDbContext db, AuditService audit, TimeProvider clock)
{
    /// <summary>Adds a new credential to the current unit of work and returns its secret.</summary>
    public string Issue(Guid agentId)
    {
        var secret = Secrets.Generate();
        db.AgentCredentials.Add(new AgentCredential { AgentId = agentId, SecretHash = Secrets.Hash(secret), CreatedAt = clock.GetUtcNow() });
        return secret;
    }

    /// <summary>First phase of rotation: the credential in use stays valid until the new one is used.</summary>
    public async Task<string> RotateAsync(Guid agentId, Guid currentCredentialId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        // Discard earlier replacements whose response never reached the agent.
        await db.AgentCredentials.Where(c => c.AgentId == agentId && c.Id != currentCredentialId && c.RevokedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.RevokedAt, now), ct);
        var secret = Issue(agentId);
        audit.Add("agent.credential_rotated", "agent", agentId);
        await db.SaveChangesAsync(ct);
        return secret;
    }

    public async Task<ServiceError?> RevokeAgentAsync(Guid agentId, CancellationToken ct)
    {
        var agent = await db.Agents.FindAsync([agentId], ct);
        if (agent is null) return ServiceError.NotFound;
        var now = clock.GetUtcNow();
        agent.RevokedAt ??= now;
        await db.AgentCredentials.Where(c => c.AgentId == agentId && c.RevokedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.RevokedAt, now), ct);
        audit.Add("agent.revoke", "agent", agentId);
        await db.SaveChangesAsync(ct);
        return null;
    }
}
