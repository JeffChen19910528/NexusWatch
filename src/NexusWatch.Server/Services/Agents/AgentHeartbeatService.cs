using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

/// <summary>Records what an agent says about itself and answers with the policy it should follow.</summary>
public sealed class AgentHeartbeatService(NexusDbContext db, SettingsService settingsService, TimeProvider clock)
{
    public async Task<HeartbeatResponse> ProcessAsync(Guid agentId, HeartbeatRequest request, CancellationToken ct)
    {
        var agent = await db.Agents.FirstAsync(a => a.Id == agentId, ct);
        var now = clock.GetUtcNow();
        agent.LastHeartbeat = now;
        agent.Version = StorageText.Truncate(request.AgentVersion, 64);
        agent.BufferedBatches = Math.Max(0, request.BufferedBatches);
        agent.DroppedBatches = Math.Max(0, request.DroppedBatches);
        agent.LastSuccessfulCollection = request.LastSuccessfulCollection?.ToUniversalTime();
        agent.CollectorsJson = StorageJson.Serialize(Sanitize(request.Collectors));
        if (AgentPayload.Present(request.IpAddresses) is { Count: > 0 } addresses)
            await db.Devices.Where(d => d.Id == agent.DeviceId).ExecuteUpdateAsync(
                u => u.SetProperty(d => d.IpAddresses, StorageText.Truncate(string.Join(", ", addresses), 1000)), ct);
        await db.SaveChangesAsync(ct);

        var settings = await settingsService.GetAsync(ct);
        var watched = await db.MonitoredServices.Where(s => s.DeviceId == agent.DeviceId && s.IsWatched).Select(s => s.Name).ToListAsync(ct);
        return new HeartbeatResponse(now,
            new AgentPolicy(settings.HeartbeatIntervalSeconds, agent.CollectionIntervalSeconds, watched), agent.RotationRequested);
    }

    /// <summary>Bounds the size of agent-supplied diagnostics and removes anything that looks like a secret.</summary>
    private static List<CollectorStatusDto> Sanitize(List<CollectorStatusDto>? collectors) =>
        (AgentPayload.Present(collectors, c => c.Collector is not null) ?? []).Take(50).Select(c => c with
        {
            Collector = StorageText.Truncate(c.Collector, 100),
            Message = c.Message is null ? null : Redactor.Redact(StorageText.Truncate(c.Message, 1000)),
            Unavailable = AgentPayload.Present(c.Unavailable)?.Take(200)
                .Select(u => u with { Message = Redactor.Redact(StorageText.Truncate(u.Message, 500)) }).ToList(),
        }).ToList();
}
