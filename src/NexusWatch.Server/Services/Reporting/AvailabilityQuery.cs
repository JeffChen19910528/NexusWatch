using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>
/// Availability is the average of a 0/1 metric: the share of successful observations. Periods without
/// observations are not counted either way.
/// </summary>
public sealed class AvailabilityQuery(NexusDbContext db, SettingsService settingsService, TimeProvider clock)
{
    private sealed record Counts(Guid DeviceId, string DimensionKey, double Up, long Count);

    /// <summary>Percentage per series over the last 24 hours, for the series list pages.</summary>
    public async Task<Dictionary<(Guid DeviceId, string DimensionKey), double>> Last24HoursAsync(
        string metric, Guid[] deviceIds, CancellationToken ct)
    {
        var since = clock.GetUtcNow().AddHours(-24);
        return (await db.MetricSamples.Where(s => deviceIds.Contains(s.DeviceId) && s.Metric == metric && s.Timestamp >= since)
                .GroupBy(s => new { s.DeviceId, s.DimensionKey })
                .Select(g => new { g.Key.DeviceId, g.Key.DimensionKey, Avg = g.Average(x => x.Value) }).ToListAsync(ct))
            .ToDictionary(x => (x.DeviceId, x.DimensionKey), x => x.Avg * 100);
    }

    public async Task<object> ReportAsync(string metric, Guid? deviceId, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var rows = await CountAsync(metric, deviceId, start, end, ct);
        var names = await db.Devices.ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        return new
        {
            metric, from = start, to = end,
            note = "Availability is the share of successful observations. Periods without observations are not counted either way.",
            items = rows.Select(r => new
            {
                r.DeviceId, deviceName = names.GetValueOrDefault(r.DeviceId), r.DimensionKey,
                target = string.Join(", ", NexusWatch.Contracts.DimensionKey.Parse(r.DimensionKey).Values),
                availabilityPercent = r.Count > 0 ? r.Up * 100 / r.Count : (double?)null, observations = r.Count,
            }).OrderBy(r => r.availabilityPercent),
        };
    }

    /// <summary>Reads raw samples or rollups, whichever history queries would use for the same range.</summary>
    private async Task<List<Counts>> CountAsync(string metric, Guid? deviceId, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var (_, resolution) = HistoryService.Plan(start, end, clock.GetUtcNow(), await settingsService.GetAsync(ct));
        if (resolution == 0)
        {
            var raw = await db.MetricSamples
                .Where(s => s.Metric == metric && s.Timestamp >= start && s.Timestamp <= end && (deviceId == null || s.DeviceId == deviceId))
                .GroupBy(s => new { s.DeviceId, s.DimensionKey })
                .Select(g => new { g.Key.DeviceId, g.Key.DimensionKey, Up = g.Sum(x => x.Value), Count = (long)g.Count() }).ToListAsync(ct);
            return raw.Select(r => new Counts(r.DeviceId, r.DimensionKey, r.Up, r.Count)).ToList();
        }

        var rolled = await db.MetricRollups
            .Where(s => s.ResolutionSeconds == resolution && s.Metric == metric && s.BucketStart >= start && s.BucketStart <= end
                        && (deviceId == null || s.DeviceId == deviceId))
            .GroupBy(s => new { s.DeviceId, s.DimensionKey })
            .Select(g => new { g.Key.DeviceId, g.Key.DimensionKey, Up = g.Sum(x => x.Sum), Count = g.Sum(x => x.Count) }).ToListAsync(ct);
        return rolled.Select(r => new Counts(r.DeviceId, r.DimensionKey, r.Up, r.Count)).ToList();
    }
}
