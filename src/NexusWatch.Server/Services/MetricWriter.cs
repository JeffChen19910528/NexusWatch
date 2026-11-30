using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>Single write path for samples from agents and from the server's own checks.</summary>
public sealed class MetricWriter(NexusDbContext db, IRealtimeNotifier realtime, TimeProvider clock)
{
    private sealed record Row(string Metric, string Key, DateTimeOffset Timestamp, double Value);

    /// <returns>Number of new rows. Replayed samples are ignored by the primary key.</returns>
    public async Task<int> WriteAsync(Guid deviceId, IReadOnlyCollection<MetricSampleDto> samples, CancellationToken ct)
    {
        if (samples.Count == 0) return 0;
        // PostgreSQL keeps microseconds; truncating first makes retried samples collide exactly.
        static DateTimeOffset Normalize(DateTimeOffset t) => new(t.UtcTicks - t.UtcTicks % 10, TimeSpan.Zero);
        var rows = samples
            .Select(s => new Row(s.Metric, DimensionKey.Create(s.Dimensions), Normalize(s.Timestamp), s.Value))
            .DistinctBy(r => (r.Metric, r.Key, r.Timestamp))
            .ToList();

        var definitions = samples.GroupBy(s => s.Metric).Select(g => (g.Key, g.First().Unit))
            .Where(d => !MetricCatalog.Units.ContainsKey(d.Key)).ToList();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        foreach (var (name, unit) in definitions)
            await db.Database.ExecuteSqlAsync(
                $"""INSERT INTO "MetricDefinitions" ("Name","Unit") VALUES ({name},{unit}) ON CONFLICT DO NOTHING""", ct);

        var inserted = await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "MetricSamples" ("DeviceId","Metric","DimensionKey","Timestamp","Value","ReceivedAt")
            SELECT @device, m, k, t, v, @received FROM unnest(@metrics, @keys, @times, @values) AS x(m, k, t, v)
            ON CONFLICT DO NOTHING
            """,
            Parameters(deviceId, rows, new NpgsqlParameter("received", clock.GetUtcNow())), ct);

        var newest = rows.GroupBy(r => (r.Metric, r.Key)).Select(g => g.MaxBy(r => r.Timestamp)!)
            .OrderBy(r => r.Metric, StringComparer.Ordinal).ThenBy(r => r.Key, StringComparer.Ordinal).ToList();
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "LatestMetrics" ("DeviceId","Metric","DimensionKey","Timestamp","Value")
            SELECT @device, m, k, t, v FROM unnest(@metrics, @keys, @times, @values) AS x(m, k, t, v)
            ON CONFLICT ("DeviceId","Metric","DimensionKey") DO UPDATE
            SET "Timestamp" = excluded."Timestamp", "Value" = excluded."Value"
            WHERE excluded."Timestamp" > "LatestMetrics"."Timestamp"
            """,
            Parameters(deviceId, newest), ct);
        await transaction.CommitAsync(ct);

        if (inserted > 0)
            await realtime.MetricsAsync(deviceId, newest.Select(r => new LiveSample(r.Metric, r.Key, r.Value, r.Timestamp)).ToList());
        return inserted;
    }

    private static object[] Parameters(Guid deviceId, List<Row> rows, params NpgsqlParameter[] extra) =>
    [
        new NpgsqlParameter("device", deviceId),
        new NpgsqlParameter("metrics", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = rows.Select(r => r.Metric).ToArray() },
        new NpgsqlParameter("keys", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = rows.Select(r => r.Key).ToArray() },
        new NpgsqlParameter("times", NpgsqlDbType.Array | NpgsqlDbType.TimestampTz) { Value = rows.Select(r => r.Timestamp).ToArray() },
        new NpgsqlParameter("values", NpgsqlDbType.Array | NpgsqlDbType.Double) { Value = rows.Select(r => r.Value).ToArray() },
        .. extra,
    ];
}
