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

    /// <returns>Number of new rows. Replayed samples are ignored by the primary key.</returns>
    public Task<int> WriteAsync(Guid deviceId, IReadOnlyCollection<MetricSampleDto> samples, CancellationToken ct) =>
        WriteManyAsync(samples.Select(s => (deviceId, s)).ToList(), ct);

    /// <summary>
    /// Writes samples of any number of devices in one transaction and a fixed number of statements, so the cost
    /// in round trips does not grow with the size of the fleet.
    /// </summary>
    public async Task<int> WriteManyAsync(IReadOnlyCollection<(Guid DeviceId, MetricSampleDto Sample)> samples, CancellationToken ct)
    {
        if (samples.Count == 0) return 0;
        // PostgreSQL keeps microseconds; truncating first makes retried samples collide exactly.
        static DateTimeOffset Normalize(DateTimeOffset t) => new(t.UtcTicks - t.UtcTicks % 10, TimeSpan.Zero);
        var rows = samples
            .Select(s => new Row(s.DeviceId, s.Sample.Metric, DimensionKey.Create(s.Sample.Dimensions),
                Normalize(s.Sample.Timestamp), s.Sample.Value))
            .DistinctBy(r => (r.DeviceId, r.Metric, r.Key, r.Timestamp))
            .ToList();

        var definitions = samples.Select(s => s.Sample).Where(s => !MetricCatalog.Units.ContainsKey(s.Metric))
            .GroupBy(s => s.Metric).Select(g => (g.Key, g.First().Unit)).ToList();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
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
        return inserted;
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
