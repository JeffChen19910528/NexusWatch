using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>Single write path for samples from agents and from the server's own checks.</summary>
public sealed class MetricWriter(NexusDbContext db, IRealtimeNotifier realtime, TimeProvider clock)
{
    private sealed record Row(Guid DeviceId, string Metric, string Key, DateTimeOffset Timestamp, double Value);
    private sealed record SeriesId(string Metric, string Key);
    private sealed record SeriesLimit(Guid DeviceId, int MaxSeries);

    /// <summary>An agent may start a series only with a sample at most this old.</summary>
    private static readonly TimeSpan NewSeriesMaxAge = TimeSpan.FromDays(1);

    /// <returns>Number of new rows. Replayed samples are ignored by the primary key.</returns>
    public Task<int> WriteAsync(Guid deviceId, IReadOnlyCollection<MetricSampleDto> samples, CancellationToken ct) =>
        WriteManyAsync(samples.Select(s => (deviceId, s)).ToList(), ct);

    /// <summary>
    /// Writes samples of any number of devices in one transaction and a fixed number of statements, so the cost
    /// in round trips does not grow with the size of the fleet.
    /// </summary>
    public async Task<int> WriteManyAsync(IReadOnlyCollection<(Guid DeviceId, MetricSampleDto Sample)> samples, CancellationToken ct) =>
        (await StoreAsync(samples, null, ct)).Inserted;

    /// <summary>
    /// The write path for data a remote agent chose: the device may hold at most <paramref name="maxSeries"/> series
    /// that agents produce. Samples of known series are always stored.
    /// </summary>
    /// <returns>Number of new rows, and number of samples refused because their series would exceed the limit.</returns>
    public Task<(int Inserted, int OverLimit)> WriteAgentAsync(
        Guid deviceId, IReadOnlyCollection<MetricSampleDto> samples, int maxSeries, CancellationToken ct) =>
        StoreAsync(samples.Select(s => (deviceId, s)).ToList(), new SeriesLimit(deviceId, maxSeries), ct);

    private async Task<(int Inserted, int OverLimit)> StoreAsync(
        IReadOnlyCollection<(Guid DeviceId, MetricSampleDto Sample)> samples, SeriesLimit? limit, CancellationToken ct)
    {
        if (samples.Count == 0) return (0, 0);
        // PostgreSQL keeps microseconds; truncating first makes retried samples collide exactly.
        static DateTimeOffset Normalize(DateTimeOffset t) => new(t.UtcTicks - t.UtcTicks % 10, TimeSpan.Zero);
        var rows = samples
            .Select(s => new Row(s.DeviceId, s.Sample.Metric, DimensionKey.Create(s.Sample.Dimensions),
                Normalize(s.Sample.Timestamp), s.Sample.Value))
            .ToList();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var overLimit = 0;
        if (limit is not null)
        {
            var refused = await RefusedSeriesAsync(limit, rows, ct);
            if (refused.Count > 0) overLimit = rows.RemoveAll(r => refused.Contains(new SeriesId(r.Metric, r.Key)));
        }
        rows = rows.DistinctBy(r => (r.DeviceId, r.Metric, r.Key, r.Timestamp)).ToList();

        // Only for stored samples, so refused series leave nothing behind. Sorted for a stable lock order.
        var stored = rows.Select(r => r.Metric).ToHashSet(StringComparer.Ordinal);
        var definitions = samples.Select(s => s.Sample)
            .Where(s => stored.Contains(s.Metric) && !MetricCatalog.Units.ContainsKey(s.Metric))
            .GroupBy(s => s.Metric).Select(g => (g.Key, g.First().Unit)).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
        foreach (var (name, unit) in definitions)
            await db.Database.ExecuteSqlAsync(
                $"""INSERT INTO "MetricDefinitions" ("Name","Unit") VALUES ({name},{unit}) ON CONFLICT DO NOTHING""", ct);

        var inserted = await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "MetricSamples" ("DeviceId","Metric","DimensionKey","Timestamp","Value","ReceivedAt")
            SELECT d, m, k, t, v, @received FROM unnest(@devices, @metrics, @keys, @times, @values) AS x(d, m, k, t, v)
            ON CONFLICT DO NOTHING
            """,
            Parameters(rows, new NpgsqlParameter("received", clock.GetUtcNow())), ct);

        // Sorted, so concurrent writers lock the rows in the same order.
        var newest = rows.GroupBy(r => (r.DeviceId, r.Metric, r.Key)).Select(g => g.MaxBy(r => r.Timestamp)!)
            .OrderBy(r => r.DeviceId).ThenBy(r => r.Metric, StringComparer.Ordinal).ThenBy(r => r.Key, StringComparer.Ordinal).ToList();
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "LatestMetrics" ("DeviceId","Metric","DimensionKey","Timestamp","Value")
            SELECT d, m, k, t, v FROM unnest(@devices, @metrics, @keys, @times, @values) AS x(d, m, k, t, v)
            ON CONFLICT ("DeviceId","Metric","DimensionKey") DO UPDATE
            SET "Timestamp" = excluded."Timestamp", "Value" = excluded."Value"
            WHERE excluded."Timestamp" > "LatestMetrics"."Timestamp"
            """,
            Parameters(newest), ct);
        await transaction.CommitAsync(ct);

        if (inserted > 0)
            foreach (var device in newest.GroupBy(r => r.DeviceId))
                await realtime.MetricsAsync(device.Key, device.Select(r => new LiveSample(r.Metric, r.Key, r.Value, r.Timestamp)).ToList());
        return (inserted, overLimit);
    }

    /// <summary>
    /// Finds the new series of a batch that must not be created. A batch with known series only costs one index
    /// lookup per series and takes no lock.
    /// </summary>
    private async Task<HashSet<SeriesId>> RefusedSeriesAsync(SeriesLimit limit, List<Row> rows, CancellationToken ct)
    {
        var series = rows.GroupBy(r => new SeriesId(r.Metric, r.Key))
            .Select(g => (Id: g.Key, Newest: g.Max(r => r.Timestamp))).ToList();
        var unknown = await UnknownAsync(limit.DeviceId, series.Select(s => s.Id).ToList(), ct);
        if (unknown.Count == 0) return [];

        // Concurrent batches of one device must not each fill the same free places. Held until commit.
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({limit.DeviceId.ToString()}, 0))", ct);
        unknown = await UnknownAsync(limit.DeviceId, [.. unknown], ct);
        if (unknown.Count == 0) return [];

        var held = await db.LatestMetrics.CountAsync(l => l.DeviceId == limit.DeviceId && l.Metric != M.DeviceUp
            && !l.Metric.StartsWith("probe.") && !l.Metric.StartsWith("snmp."), ct);
        var free = Math.Max(0, limit.MaxSeries - held);

        // A series enters the live table with the age of its first sample, and retention removes it by that age. Without
        // this bound, back-dated samples would free their place again almost at once and the limit would not hold.
        var oldestNew = clock.GetUtcNow() - NewSeriesMaxAge;
        var admitted = series.Where(s => unknown.Contains(s.Id) && s.Newest >= oldestNew)
            .Take(free).Select(s => s.Id).ToHashSet();
        unknown.ExceptWith(admitted);
        return unknown;
    }

    private async Task<HashSet<SeriesId>> UnknownAsync(Guid deviceId, List<SeriesId> series, CancellationToken ct) =>
        (await db.Database.SqlQueryRaw<SeriesId>(
            """
            SELECT x.m AS "Metric", x.k AS "Key" FROM unnest(@metrics, @keys) AS x(m, k)
            WHERE NOT EXISTS (SELECT 1 FROM "LatestMetrics" l
                              WHERE l."DeviceId" = @device AND l."Metric" = x.m AND l."DimensionKey" = x.k)
            """,
            new NpgsqlParameter("device", deviceId),
            new NpgsqlParameter("metrics", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = series.Select(s => s.Metric).ToArray() },
            new NpgsqlParameter("keys", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = series.Select(s => s.Key).ToArray() })
            .ToListAsync(ct)).ToHashSet();

    private static object[] Parameters(List<Row> rows, params NpgsqlParameter[] extra) =>
    [
        new NpgsqlParameter("devices", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = rows.Select(r => r.DeviceId).ToArray() },
        new NpgsqlParameter("metrics", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = rows.Select(r => r.Metric).ToArray() },
        new NpgsqlParameter("keys", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = rows.Select(r => r.Key).ToArray() },
        new NpgsqlParameter("times", NpgsqlDbType.Array | NpgsqlDbType.TimestampTz) { Value = rows.Select(r => r.Timestamp).ToArray() },
        new NpgsqlParameter("values", NpgsqlDbType.Array | NpgsqlDbType.Double) { Value = rows.Select(r => r.Value).ToArray() },
        .. extra,
    ];
}
