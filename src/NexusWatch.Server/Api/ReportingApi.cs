using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

/// <summary>Read-only reports: the overview dashboard, analytics and capacity planning.</summary>
public static class ReportingApi
{
    private static readonly string[] AvailabilityMetrics =
        [M.ProbeUp, M.ServiceUp, M.IisSiteUp, M.IisPoolUp, M.DeviceUp, M.SnmpUp, M.VmUp, M.HypervisorUp];

    public static void MapReportingApi(this IEndpointRouteBuilder app)
    {
        var read = app.MapGroup("/api/v1").RequireAuthorization(Perm.Read);

        read.MapGet("/overview", async (OverviewQuery overview, CancellationToken ct, string? environment, Guid? groupId, Guid? deviceId) =>
            Results.Ok(await overview.GetAsync(environment, groupId, deviceId, ct)));

        read.MapGet("/databases", async (DatabaseStatusQuery databases, CancellationToken ct, string? environment, Guid? groupId, Guid? deviceId) =>
            Results.Ok(await databases.GetAsync(environment, groupId, deviceId, ct)));

        MapAnalytics(read);
        MapCapacity(read);
    }

    private static void MapAnalytics(RouteGroupBuilder read)
    {
        read.MapGet("/analytics/availability", async (AvailabilityQuery availability, TimeProvider clock, CancellationToken ct,
            string metric, Guid? deviceId, string? range, DateTimeOffset? from, DateTimeOffset? to) =>
        {
            if (!AvailabilityMetrics.Contains(metric)) return EndpointExtensions.Invalid("The metric is not an availability metric.");
            if (!TimeRange.TryParse(range ?? "24h", from, to, clock.GetUtcNow(), out var start, out var end))
                return EndpointExtensions.Invalid(TimeRange.Error);
            return Results.Ok(await availability.ReportAsync(metric, deviceId, start, end, ct));
        });

        read.MapGet("/analytics/alert-frequency", async (NexusDbContext db, TimeProvider clock, CancellationToken ct,
            string? range, DateTimeOffset? from, DateTimeOffset? to) =>
        {
            if (!TimeRange.TryParse(range ?? "7d", from, to, clock.GetUtcNow(), out var start, out var end))
                return EndpointExtensions.Invalid(TimeRange.Error);
            var hourly = end - start <= TimeSpan.FromHours(48);
            var rows = await db.Alerts.Where(a => a.TriggeredAt >= start && a.TriggeredAt <= end)
                .Select(a => new { a.TriggeredAt, a.Severity }).ToListAsync(ct);
            return Results.Ok(new
            {
                from = start, to = end, bucket = hourly ? "hour" : "day",
                items = rows.GroupBy(r =>
                    {
                        var t = r.TriggeredAt.ToUniversalTime();
                        return (At: new DateTimeOffset(t.Year, t.Month, t.Day, hourly ? t.Hour : 0, 0, 0, TimeSpan.Zero), r.Severity);
                    })
                    .Select(g => new { t = g.Key.At, severity = g.Key.Severity, count = g.Count() }).OrderBy(x => x.t),
            });
        });
    }

    private static void MapCapacity(RouteGroupBuilder read)
    {
        read.MapGet("/capacity/disks", async (CapacityReports capacity, CancellationToken ct, Guid? deviceId) =>
            Results.Ok(await capacity.DisksAsync(deviceId, ct)));

        read.MapGet("/capacity/resources", async (CapacityReports capacity, CancellationToken ct, int? days) =>
            Results.Ok(await capacity.ResourcesAsync(days, ct)));

        read.MapGet("/capacity/virtualization", async (CapacityReports capacity, CancellationToken ct) =>
            Results.Ok(await capacity.VirtualizationAsync(ct)));
    }
}
