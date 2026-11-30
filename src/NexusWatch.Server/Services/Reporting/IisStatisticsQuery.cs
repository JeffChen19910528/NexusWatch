using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>Request totals per IIS site, from the log metrics.</summary>
public sealed class IisStatisticsQuery(NexusDbContext db, TimeProvider clock)
{
    private sealed record MetricTotal(Guid DeviceId, string Metric, string DimensionKey, double Sum, long Count, double Max);

    public async Task<object> GetAsync(Guid? deviceId, DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        var end = (to ?? clock.GetUtcNow()).ToUniversalTime();
        var start = (from ?? end.AddHours(-24)).ToUniversalTime();
        var rows = await TotalsAsync(deviceId, start, end, ct);
        var names = await db.Devices.ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        return new
        {
            from = start, to = end,
            note = "Totals come from IIS W3C logs read by the agent. An empty list means no log data was collected, not zero requests.",
            sites = rows.GroupBy(r => (r.DeviceId, r.DimensionKey))
                .Select(g => Site(g.Key.DeviceId, names.GetValueOrDefault(g.Key.DeviceId), g.Key.DimensionKey, g.ToList())).ToList(),
        };
    }

    /// <summary>Rollups keep Sum, so request counts stay exact over any range.</summary>
    private async Task<List<MetricTotal>> TotalsAsync(Guid? deviceId, DateTimeOffset start, DateTimeOffset end, CancellationToken ct) =>
        (await db.MetricRollups.AsNoTracking()
            .Where(r => r.ResolutionSeconds == 300 && r.Metric.StartsWith("iis.log.") && r.BucketStart >= start && r.BucketStart <= end
                        && (deviceId == null || r.DeviceId == deviceId))
            .GroupBy(r => new { r.DeviceId, r.Metric, r.DimensionKey })
            .Select(g => new { g.Key.DeviceId, g.Key.Metric, g.Key.DimensionKey, Sum = g.Sum(x => x.Sum), Count = g.Sum(x => x.Count), Max = g.Max(x => x.Max) })
            .ToListAsync(ct))
        .Select(r => new MetricTotal(r.DeviceId, r.Metric, r.DimensionKey, r.Sum, r.Count, r.Max)).ToList();

    private static object Site(Guid deviceId, string? deviceName, string dimensionKey, List<MetricTotal> totals)
    {
        double? Total(string metric) => totals.FirstOrDefault(x => x.Metric == metric)?.Sum;
        var response = totals.FirstOrDefault(x => x.Metric == M.IisLogResponseAvg);
        return new
        {
            DeviceId = deviceId, deviceName,
            site = DimensionKey.Parse(dimensionKey).GetValueOrDefault("site"),
            requests = Total(M.IisLogRequests), status2xx = Total(M.IisLog2xx), status3xx = Total(M.IisLog3xx),
            status4xx = Total(M.IisLog4xx), status5xx = Total(M.IisLog5xx),
            averageIntervalResponseMs = response is { Count: > 0 } ? response.Sum / response.Count : (double?)null,
            maxIntervalP95Ms = totals.FirstOrDefault(x => x.Metric == M.IisLogResponseP95)?.Max,
        };
    }
}
