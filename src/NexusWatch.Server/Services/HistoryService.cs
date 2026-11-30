using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed record HistoryPoint(DateTimeOffset T, double Avg, double Min, double Max);
public sealed record HistorySeries(string DimensionKey, Dictionary<string, string> Dimensions, List<HistoryPoint> Points);
public sealed record HistoryResult(
    string Metric, string Unit, DateTimeOffset From, DateTimeOffset To, int BucketSeconds, string Source,
    List<HistorySeries> Series, bool Truncated);

public sealed class HistoryService(NexusDbContext db, SettingsService settingsService, TimeProvider clock)
{
    private const int TargetPoints = 360;
    private const int MaxSeries = 40;
    private static readonly int[] Steps = [10, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 21600, 43200, 86400];

    private sealed record Row(string DimensionKey, DateTimeOffset T, double Avg, double Min, double Max);

    /// <summary>Picks the finest source that both covers the range under retention and keeps the point count bounded.</summary>
    public static (int BucketSeconds, int SourceResolution) Plan(DateTimeOffset from, DateTimeOffset to, DateTimeOffset now, PlatformSettings s)
    {
        var ideal = (to - from).TotalSeconds / TargetPoints;
        var bucket = Steps.FirstOrDefault(x => x >= ideal, 86400);
        var age = now - from;
        var rawCovers = age <= TimeSpan.FromDays(s.RawRetentionDays) + TimeSpan.FromMinutes(5);
        var fiveCovers = age <= TimeSpan.FromDays(s.FiveMinuteRetentionDays) + TimeSpan.FromMinutes(5);
        if (bucket < 300 && rawCovers) return (bucket, 0);
        if (bucket < 3600 && fiveCovers) return (Math.Max(bucket, 300), 300);
        return (Math.Max(bucket, 3600), 3600);
    }

    public async Task<HistoryResult> QueryAsync(
        Guid deviceId, string metric, string? dimensionKey, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        from = from.ToUniversalTime();
        to = to.ToUniversalTime();
        var (bucket, resolution) = Plan(from, to, clock.GetUtcNow(), await settingsService.GetAsync(ct));
        var width = TimeSpan.FromSeconds(bucket);

        var keyQuery = resolution == 0
            ? db.MetricSamples.Where(s => s.DeviceId == deviceId && s.Metric == metric && s.Timestamp >= from && s.Timestamp <= to)
                .Select(s => s.DimensionKey)
            : db.MetricRollups.Where(s => s.ResolutionSeconds == resolution && s.DeviceId == deviceId && s.Metric == metric
                                          && s.BucketStart >= from && s.BucketStart <= to).Select(s => s.DimensionKey);
        if (dimensionKey is not null) keyQuery = keyQuery.Where(k => k == dimensionKey);
        var keys = await keyQuery.Distinct().OrderBy(k => k).Take(MaxSeries + 1).ToListAsync(ct);
        var truncated = keys.Count > MaxSeries;
        var wanted = keys.Take(MaxSeries).ToArray();

        var rows = resolution == 0
            ? await db.Database.SqlQuery<Row>(
                $"""
                SELECT "DimensionKey", date_bin({width}, "Timestamp", timestamptz '2000-01-01 00:00:00+00') AS "T",
                       avg("Value") AS "Avg", min("Value") AS "Min", max("Value") AS "Max"
                FROM "MetricSamples"
                WHERE "DeviceId" = {deviceId} AND "Metric" = {metric} AND "DimensionKey" = ANY({wanted})
                  AND "Timestamp" >= {from} AND "Timestamp" <= {to}
                GROUP BY 1, 2 ORDER BY 1, 2
                """).ToListAsync(ct)
            : await db.Database.SqlQuery<Row>(
                $"""
                SELECT "DimensionKey", date_bin({width}, "BucketStart", timestamptz '2000-01-01 00:00:00+00') AS "T",
                       sum("Sum") / sum("Count") AS "Avg", min("Min") AS "Min", max("Max") AS "Max"
                FROM "MetricRollups"
                WHERE "ResolutionSeconds" = {resolution} AND "DeviceId" = {deviceId} AND "Metric" = {metric}
                  AND "DimensionKey" = ANY({wanted}) AND "BucketStart" >= {from} AND "BucketStart" <= {to}
                GROUP BY 1, 2 ORDER BY 1, 2
                """).ToListAsync(ct);

        var unit = MetricCatalog.Units.GetValueOrDefault(metric)
                   ?? (await db.MetricDefinitions.AsNoTracking().FirstOrDefaultAsync(d => d.Name == metric, ct))?.Unit
                   ?? MetricUnits.Count;
        var series = rows.GroupBy(r => r.DimensionKey)
            .Select(g => new HistorySeries(g.Key, DimensionKey.Parse(g.Key), g.Select(r => new HistoryPoint(r.T, r.Avg, r.Min, r.Max)).ToList()))
            .ToList();
        var source = resolution == 0 ? "raw" : resolution == 300 ? "5-minute rollup" : "1-hour rollup";
        return new HistoryResult(metric, unit, from, to, bucket, source, series, truncated);
    }
}
