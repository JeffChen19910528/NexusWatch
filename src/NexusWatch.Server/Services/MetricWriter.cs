using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>Single write path for samples from agents and from the server's own checks.</summary>
public sealed class MetricWriter(NexusDbContext db, AgentSeriesLimiter limiter, IRealtimeNotifier realtime, TimeProvider clock)
{
    private sealed record Row(Guid DeviceId, string Metric, string Key, DateTimeOffset Timestamp, double Value);
    private sealed record SeriesLimit(Guid DeviceId, int MaxSeries);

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
            var series = rows.GroupBy(r => new SeriesId(r.Metric, r.Key))
                .Select(g => (Id: g.Key, Newest: g.Max(r => r.Timestamp))).ToList();
            var refused = await limiter.RefusedAsync(limit.DeviceId, limit.MaxSeries, series, ct);
            if (refused.Count > 0) overLimit = rows.RemoveAll(r => refused.Contains(new SeriesId(r.Metric, r.Key)));
        }
        rows = rows.DistinctBy(r => (r.DeviceId, r.Metric, r.Key, r.Timestamp)).ToList();

        // Only for stored samples, so refused series leave nothing behind. Sorted for a stable lock order.
        var stored = rows.Select(r => r.Metric).ToHashSet(StringComparer.Ordinal);
        var definitions = samples.Select(s => s.Sample)
            .Where(s => stored.Contains(s.Metric) && !MetricCatalog.Units.ContainsKey(s.Metric))
            .GroupBy(s => s.Metric).Select(g => (g.Key, g.First().Unit)).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
        await StoreDefinitionsAsync(definitions, ct);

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

    /// <summary>One statement for all custom metrics of a batch.</summary>
    private async Task StoreDefinitionsAsync(List<(string Name, string Unit)> definitions, CancellationToken ct)
    {
        if (definitions.Count == 0) return;
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "MetricDefinitions" ("Name","Unit")
            SELECT n, u FROM unnest(@names, @units) AS x(n, u) ON CONFLICT DO NOTHING
            """,
            new object[]
            {
                new NpgsqlParameter("names", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = definitions.Select(d => d.Name).ToArray() },
                new NpgsqlParameter("units", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = definitions.Select(d => d.Unit).ToArray() },
            }, ct);
    }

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
