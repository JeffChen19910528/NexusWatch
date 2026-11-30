using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>
/// Must be called by anything that stops producing a series (unwatching a service, editing or deleting a
/// check). Otherwise its alert stays open, because missing data deliberately never resolves an alert.
/// </summary>
public sealed class SeriesRetirementService(NexusDbContext db, TimeProvider clock)
{
    /// <summary>Removes the live series and closes their alerts. The caller's SaveChanges commits both.</summary>
    /// <param name="dimensions">Only series that include these dimensions; null retires every series with the prefix.</param>
    public async Task RetireAsync(Guid deviceId, string metricPrefix, string? dimensions, CancellationToken ct)
    {
        bool Affected(string key) => dimensions is null || DimensionKey.Includes(key, dimensions);

        var latest = await db.LatestMetrics.Where(l => l.DeviceId == deviceId && l.Metric.StartsWith(metricPrefix)).ToListAsync(ct);
        db.LatestMetrics.RemoveRange(latest.Where(l => Affected(l.DimensionKey)));

        var alerts = await db.Alerts
            .Where(a => a.DeviceId == deviceId && a.Status != AlertStatus.Resolved && a.Metric.StartsWith(metricPrefix)).ToListAsync(ct);
        foreach (var alert in alerts.Where(a => Affected(a.DimensionKey)))
            alert.Resolve(clock.GetUtcNow(), "system (monitoring removed)");
    }
}
