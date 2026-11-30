using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

public static class MetricsApi
{
    public static void MapMetricsApi(this IEndpointRouteBuilder app)
    {
        var metrics = app.MapGroup("/api/v1/metrics").RequireAuthorization(Perm.Read);

        metrics.MapGet("/definitions", async (NexusDbContext db, CancellationToken ct) =>
            Results.Ok(await db.MetricDefinitions.AsNoTracking().OrderBy(d => d.Name).ToListAsync(ct)));

        metrics.MapGet("/", async (Guid deviceId, NexusDbContext db, TimeProvider clock, CancellationToken ct, string? metric,
            string? range, DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize) =>
        {
            if (!TimeRange.TryParse(range, from, to, clock.GetUtcNow(), out var start, out var end)) return EndpointExtensions.Invalid(TimeRange.Error);
            var query = db.MetricSamples.AsNoTracking().Where(s => s.DeviceId == deviceId && s.Timestamp >= start && s.Timestamp <= end);
            if (!string.IsNullOrEmpty(metric)) query = query.Where(s => s.Metric == metric);
            return Results.Ok(await query.OrderByDescending(s => s.Timestamp).ThenBy(s => s.Metric).ThenBy(s => s.DimensionKey)
                .Select(s => new { s.Metric, s.DimensionKey, s.Value, s.Timestamp, s.ReceivedAt }).ToPagedAsync(page, pageSize, ct));
        });

        metrics.MapGet("/latest", async (Guid deviceId, NexusDbContext db, SettingsService settings, TimeProvider clock, CancellationToken ct) =>
        {
            var staleBefore = clock.GetUtcNow().AddSeconds(-(await settings.GetAsync(ct)).StaleDataSeconds);
            var rows = await db.LatestMetrics.AsNoTracking().Where(l => l.DeviceId == deviceId)
                .OrderBy(l => l.Metric).ThenBy(l => l.DimensionKey).ToListAsync(ct);
            var units = await db.MetricDefinitions.AsNoTracking().ToDictionaryAsync(d => d.Name, d => d.Unit, ct);
            return Results.Ok(rows.Select(l => new
            {
                l.Metric, l.DimensionKey, dimensions = DimensionKey.Parse(l.DimensionKey), l.Value,
                unit = units.GetValueOrDefault(l.Metric, MetricUnits.Count), l.Timestamp, stale = l.Timestamp < staleBefore,
            }));
        });

        metrics.MapGet("/history", async (Guid deviceId, string metric, HistoryService history, TimeProvider clock, CancellationToken ct,
            string? dimensionKey, string? range, DateTimeOffset? from, DateTimeOffset? to) =>
            TimeRange.TryParse(range, from, to, clock.GetUtcNow(), out var start, out var end)
                ? Results.Ok(await history.QueryAsync(deviceId, metric, dimensionKey, start, end, ct))
                : EndpointExtensions.Invalid(TimeRange.Error));
    }
}
