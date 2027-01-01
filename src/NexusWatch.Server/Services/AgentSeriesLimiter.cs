using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed record SeriesId(string Metric, string Key);

/// <summary>Decides which new series an agent may still start, so one agent cannot grow the live table without bound.</summary>
public sealed class AgentSeriesLimiter(NexusDbContext db, TimeProvider clock)
{
    /// <summary>An agent may start a series only with a sample at most this old.</summary>
    private static readonly TimeSpan NewSeriesMaxAge = TimeSpan.FromDays(1);

    /// <summary>
    /// Finds the new series of a batch that must not be created. A batch with known series only costs one index
    /// lookup per series and takes no lock. Must run inside the transaction that stores the batch.
    /// </summary>
    /// <param name="batch">Each series of the batch once, with the time of its newest sample.</param>
    public async Task<HashSet<SeriesId>> RefusedAsync(
        Guid deviceId, int maxSeries, IReadOnlyList<(SeriesId Id, DateTimeOffset Newest)> batch, CancellationToken ct)
    {
        var unknown = await UnknownAsync(deviceId, batch.Select(s => s.Id).ToList(), ct);
        if (unknown.Count == 0) return [];

        // Concurrent batches of one device must not each fill the same free places. Held until commit.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({deviceId.ToString()}, 0))", ct);
        unknown = await UnknownAsync(deviceId, [.. unknown], ct);
        if (unknown.Count == 0) return [];

        var held = await db.LatestMetrics.CountAsync(l => l.DeviceId == deviceId && l.Metric != M.DeviceUp
            && !l.Metric.StartsWith("probe.") && !l.Metric.StartsWith("snmp."), ct);
        var free = Math.Max(0, maxSeries - held);

        // A series enters the live table with the age of its first sample, and retention removes it by that age. Without
        // this bound, back-dated samples would free their place again almost at once and the limit would not hold.
        var oldestNew = clock.GetUtcNow() - NewSeriesMaxAge;
        var admitted = batch.Where(s => unknown.Contains(s.Id) && s.Newest >= oldestNew)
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
}
