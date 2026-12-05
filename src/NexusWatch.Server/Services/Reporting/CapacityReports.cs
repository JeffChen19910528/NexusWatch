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
        var history = await DiskTrendsAsync(deviceId, ct);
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
                forecast = CapacityPlanner.Forecast(history.GetValueOrDefault((l.DeviceId, l.DimensionKey)), total),
            };
        }).OrderBy(x => x.forecast.DaysUntilExhaustion ?? double.MaxValue).ThenByDescending(x => x.usagePercent).ToList();
    }

    private sealed record TrendRow(
        Guid DeviceId, string DimensionKey, int PointCount, DateTimeOffset First, DateTimeOffset Last,
        double? Slope, double? RSquared, double Latest);

    /// <summary>
    /// The least-squares line of each disk over 90 days of hourly buckets. The database does the arithmetic and
    /// returns one row per disk instead of up to 2160 points per disk.
    /// </summary>
    private async Task<Dictionary<(Guid, string), UsageTrend>> DiskTrendsAsync(Guid? deviceId, CancellationToken ct)
    {
        var since = clock.GetUtcNow().AddDays(-90);
        var allDevices = deviceId is null;
        var device = deviceId ?? Guid.Empty;
        // max(ARRAY[x, y]) is the pair with the greatest x: the latest value without sorting the group.
        var rows = await db.Database.SqlQuery<TrendRow>(
            $"""
            SELECT "DeviceId", "DimensionKey", count(*)::int AS "PointCount", min(t) AS "First", max(t) AS "Last",
                   regr_slope(y, x) AS "Slope", regr_r2(y, x) AS "RSquared", (max(ARRAY[x, y]))[2] AS "Latest"
            FROM (SELECT "DeviceId", "DimensionKey", "BucketStart" AS t, "Sum" / "Count" AS y,
                         (extract(epoch FROM "BucketStart") / 86400)::float8 AS x
                  FROM "MetricRollups"
                  WHERE "ResolutionSeconds" = 3600 AND "Metric" = {M.DiskUsed} AND "BucketStart" >= {since}
                    AND ({allDevices} OR "DeviceId" = {device})) AS r
            GROUP BY "DeviceId", "DimensionKey"
            """).ToListAsync(ct);
        return rows.ToDictionary(r => (r.DeviceId, r.DimensionKey),
            r => new UsageTrend(r.PointCount, r.First, r.Last, r.Slope ?? 0, r.RSquared ?? 1, r.Latest));
    }

    private sealed record ResourceRow(
        Guid DeviceId, string Metric, int PointCount, double Average, double P95, double Peak, double PeakAtEpoch,
        double PercentAbove);

    public async Task<object> ResourcesAsync(int? days, CancellationToken ct)
    {
        var window = Math.Clamp(days ?? 7, 1, 30);
        var since = clock.GetUtcNow().AddDays(-window);
        string[] metrics = [M.CpuUsage, M.MemUsage];
        // percentile_disc is the nearest-rank percentile that CapacityPlanner.Statistics computes.
        var rows = await db.Database.SqlQuery<ResourceRow>(
            $"""
            SELECT "DeviceId", "Metric", count(*)::int AS "PointCount", avg(v) AS "Average",
                   percentile_disc(0.95) WITHIN GROUP (ORDER BY v) AS "P95", max("Max") AS "Peak",
                   (max(ARRAY["Max", extract(epoch FROM "BucketStart")::float8]))[2] AS "PeakAtEpoch",
                   (100.0 * count(*) FILTER (WHERE v >= 80) / count(*))::float8 AS "PercentAbove"
            FROM (SELECT "DeviceId", "Metric", "BucketStart", "Max", "Sum" / "Count" AS v
                  FROM "MetricRollups"
                  WHERE "ResolutionSeconds" = 300 AND "Metric" = ANY({metrics}) AND "BucketStart" >= {since}) AS r
            GROUP BY "DeviceId", "Metric"
            """).ToListAsync(ct);
        var names = await DeviceNamesAsync(ct);
        var expected = window * 288.0;

        return new
        {
            days = window,
            note = "Statistics use 5-minute averages; peak is the highest individual sample. Coverage shows how much of the window has data.",
            items = rows.Select(r => new
            {
                r.DeviceId, deviceName = names.GetValueOrDefault(r.DeviceId), metric = r.Metric,
                average = r.Average, p95 = r.P95, peak = r.Peak,
                peakAt = DateTimeOffset.FromUnixTimeSeconds((long)r.PeakAtEpoch),
                percentOfTimeAbove80 = r.PercentAbove,
                coveragePercent = Math.Min(100, r.PointCount * 100 / expected),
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
