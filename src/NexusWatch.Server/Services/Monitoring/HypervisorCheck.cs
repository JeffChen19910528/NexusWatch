using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Monitoring;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

/// <summary>Collection from hypervisors that the server connects to itself.</summary>
public sealed class HypervisorCheck(
    NexusDbContext db, IEnumerable<IHypervisorProvider> providers, SecretProtector protector, HypervisorStore store,
    MetricWriter writer, TimeProvider clock) : IAgentlessCheck
{
    public async Task<List<Guid>> FindDueAsync(DateTimeOffset now, CancellationToken ct) =>
        (await db.Hypervisors.AsNoTracking().Where(h => h.Enabled && h.Endpoint != null)
            .Select(h => new { h.Id, h.CollectedAt, h.IntervalSeconds }).ToListAsync(ct))
        .Where(h => Schedule.IsDue(h.CollectedAt, h.IntervalSeconds, now)).Select(h => h.Id).ToList();

    public async Task RunAsync(Guid targetId, CancellationToken ct)
    {
        var row = await db.Hypervisors.AsNoTracking().FirstOrDefaultAsync(h => h.Id == targetId, ct);
        if (row?.Endpoint is null) return;

        var result = await CollectAsync(row, row.Endpoint, ct);
        var at = clock.GetUtcNow();
        await store.ApplyAsync(row.DeviceId, result, at, ct);
        await db.SaveChangesAsync(ct);
        await writer.WriteAsync(row.DeviceId, HypervisorSamples.From(result, at), ct);
    }

    private async Task<HypervisorDto> CollectAsync(Hypervisor row, string endpoint, CancellationToken ct)
    {
        var provider = providers.FirstOrDefault(p => p.Provider == row.Provider);
        if (provider is null)
            return new HypervisorDto(row.Provider, row.Name, false, $"No server-side provider named '{row.Provider}' is available.",
                null, null, null, null, null, []);

        var password = protector.Unprotect(row.ProtectedPassword) ?? "";
        return await provider.CollectAsync(
            new HypervisorConnection(row.Name, endpoint, row.Username ?? "", password, row.CertificateThumbprint), ct);
    }
}
