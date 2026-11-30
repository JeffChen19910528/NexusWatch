using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>Capacity planning: loads the history and leaves the statistics to <see cref="CapacityPlanner"/>.</summary>
public sealed class CapacityReports(NexusDbContext db, TimeProvider clock)
{
    public async Task<object> DisksAsync(Guid? deviceId, CancellationToken ct)
    {
        var latest = await db.LatestMetrics.AsNoTracking()
            .Where(l => (l.Metric == M.DiskTotal || l.Metric == M.DiskUsed) && (deviceId == null || l.DeviceId == deviceId)).ToListAsync(ct);
        var since = clock.GetUtcNow().AddDays(-90);
        var history = (await db.MetricRollups.AsNoTracking()
                .Where(r => r.ResolutionSeconds == 3600 && r.Metric == M.DiskUsed && r.BucketStart >= since && (deviceId == null || r.DeviceId == deviceId))
                .Select(r => new { r.DeviceId, r.DimensionKey, r.BucketStart, r.Sum, r.Count }).ToListAsync(ct))
            .ToLookup(r => (r.DeviceId, r.DimensionKey), r => new Observation(r.BucketStart, r.Sum / r.Count));
        var names = await DeviceNamesAsync(ct);
        var totals = latest.Where(l => l.Metric == M.DiskTotal).ToDictionary(l => (l.DeviceId, l.DimensionKey), l => l.Value);

        return latest.Where(l => l.Metric == M.DiskUsed && totals.ContainsKey((l.DeviceId, l.DimensionKey))).Select(l =>
        {
            var total = totals[(l.DeviceId, l.DimensionKey)];
            return new
            {
                l.DeviceId, deviceName = names.GetValueOrDefault(l.DeviceId),
                disk = DimensionKey.Parse(l.DimensionKey).GetValueOrDefault("disk"), l.DimensionKey,
                totalBytes = total, usedBytes = l.Value, usagePercent = total > 0 ? l.Value * 100 / total : (double?)null,
                asOf = l.Timestamp,
                forecast = CapacityPlanner.Forecast(history[(l.DeviceId, l.DimensionKey)].OrderBy(o => o.Timestamp).ToList(), total),
            };
        }).OrderBy(x => x.forecast.DaysUntilExhaustion ?? double.MaxValue).ThenByDescending(x => x.usagePercent).ToList();
    }

    public async Task<object> ResourcesAsync(int? days, CancellationToken ct)
    {
        var window = Math.Clamp(days ?? 7, 1, 30);
        var since = clock.GetUtcNow().AddDays(-window);
        var rows = await db.MetricRollups.AsNoTracking()
            .Where(r => r.ResolutionSeconds == 300 && (r.Metric == M.CpuUsage || r.Metric == M.MemUsage) && r.BucketStart >= since)
            .Select(r => new { r.DeviceId, r.Metric, r.BucketStart, r.Sum, r.Count, r.Max }).ToListAsync(ct);
        var names = await DeviceNamesAsync(ct);
        var expected = window * 288.0;

        return new
        {
            days = window,
            note = "Statistics use 5-minute averages; peak is the highest individual sample. Coverage shows how much of the window has data.",
            items = rows.GroupBy(r => (r.DeviceId, r.Metric)).Select(g =>
            {
                var stats = CapacityPlanner.Statistics(g.Select(r => new Observation(r.BucketStart, r.Sum / r.Count)).ToList(), 80);
                var peak = g.MaxBy(r => r.Max)!;
                return new
                {
                    g.Key.DeviceId, deviceName = names.GetValueOrDefault(g.Key.DeviceId), metric = g.Key.Metric,
                    average = stats.Average, p95 = stats.P95, peak = peak.Max, peakAt = peak.BucketStart,
                    percentOfTimeAbove80 = stats.PercentOfTimeAbove,
                    coveragePercent = Math.Min(100, g.Count() * 100 / expected),
                };
            }).OrderByDescending(x => x.p95).ToList(),
        };
    }

    public async Task<object> VirtualizationAsync(CancellationToken ct)
    {
        var hypervisors = await db.Hypervisors.AsNoTracking().OrderBy(h => h.Name).ToListAsync(ct);
        var vms = (await db.VirtualMachines.AsNoTracking().ToListAsync(ct)).ToLookup(v => v.HypervisorId);
        return hypervisors.Select(h => Allocation(h, vms[h.Id].ToList())).ToList();
    }

    private static object Allocation(Hypervisor h, List<VirtualMachine> vms)
    {
        // A total is only meaningful when every VM reports its allocation.
        static long? CompleteSum(IReadOnlyList<long?> values) => values.All(v => v is not null) ? values.Sum(v => v!.Value) : null;
        var allocatedVcpu = CompleteSum(vms.Select(v => (long?)v.AllocatedVcpu).ToList());
        var allocatedMemory = CompleteSum(vms.Select(v => v.AllocatedMemoryBytes).ToList());
        return new
        {
            h.Id, h.Name, h.Provider, h.Connected, h.CollectedAt, vmCount = vms.Count, h.HostLogicalCores, h.HostMemoryBytes,
            allocatedVcpu, allocatedMemoryBytes = allocatedMemory,
            vcpuPerLogicalCore = allocatedVcpu is { } c && h.HostLogicalCores is > 0 ? (double)c / h.HostLogicalCores : null,
            memoryAllocationPercent = allocatedMemory is { } m && h.HostMemoryBytes is > 0 ? m * 100.0 / h.HostMemoryBytes : null,
            h.HostCpuUsagePercent, h.HostMemoryUsagePercent,
        };
    }

    private Task<Dictionary<Guid, string>> DeviceNamesAsync(CancellationToken ct) =>
        db.Devices.ToDictionaryAsync(d => d.Id, d => d.Name, ct);
}
