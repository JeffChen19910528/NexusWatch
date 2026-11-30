using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;
using Severity = NexusWatch.Core.Severity;

namespace NexusWatch.Server.Api;

public sealed record AcknowledgeRequest(string? Note, string? Owner);
public sealed record SuppressRequest(int Minutes);

public static class AlertsApi
{
    private static object Shape(Alert a) => new
    {
        a.Id, a.RuleId, a.RuleName, a.DeviceId, deviceName = a.Device?.Name, a.Metric, a.DimensionKey,
        dimensions = DimensionKey.Parse(a.DimensionKey), a.Severity, a.Status, a.Message, a.TriggerValue, a.LastValue, a.Threshold,
        a.TriggeredAt, a.LastEvaluatedAt, a.ResolvedAt, a.ResolvedBy, a.SuppressedUntil, a.Owner, a.OccurrenceCount,
    };

    public static void MapAlertsApi(this IEndpointRouteBuilder app)
    {
        var alerts = app.MapGroup("/api/v1/alerts").RequireAuthorization(Perm.Read);

        alerts.MapGet("/", async (NexusDbContext db, CancellationToken ct, AlertStatus? status, Severity? severity, Guid? deviceId,
            bool? open, int? page, int? pageSize) =>
        {
            var query = db.Alerts.AsNoTracking().Include(a => a.Device).AsQueryable();
            if (status is not null) query = query.Where(a => a.Status == status);
            if (open == true) query = query.Where(a => a.Status != AlertStatus.Resolved);
            if (severity is not null) query = query.Where(a => a.Severity == severity);
            if (deviceId is not null) query = query.Where(a => a.DeviceId == deviceId);
            var result = await query.OrderBy(a => a.Status == AlertStatus.Resolved).ThenByDescending(a => a.TriggeredAt).ThenBy(a => a.Id)
                .ToPagedAsync(page, pageSize, ct);
            return Results.Ok(result.Map(Shape));
        });

        alerts.MapGet("/{id:guid}", async (Guid id, NexusDbContext db, CancellationToken ct) =>
        {
            var alert = await db.Alerts.AsNoTracking().Include(a => a.Device).Include(a => a.Acknowledgments).FirstOrDefaultAsync(a => a.Id == id, ct);
            if (alert is null) return Results.NotFound();
            var notifications = await (from n in db.NotificationHistory.AsNoTracking()
                join c in db.NotificationChannels on n.ChannelId equals c.Id
                where n.AlertId == id
                orderby n.CreatedAt
                select new { channel = c.Name, n.Kind, n.Status, n.CreatedAt, n.SentAt, n.Attempts, n.Error }).ToListAsync(ct);
            return Results.Ok(new
            {
                alert = Shape(alert),
                acknowledgments = alert.Acknowledgments.OrderBy(a => a.At).Select(a => new { a.User, a.Note, a.At }),
                notifications,
            });
        });

        alerts.MapPost("/{id:guid}/acknowledge", async (Guid id, AcknowledgeRequest request, AlertActionService actions,
                    HttpContext http, CancellationToken ct) =>
                (await actions.AcknowledgeAsync(id, http.User.Identity!.Name!, request.Owner, request.Note, ct)).NoContent())
            .RequireAuthorization(Perm.AlertsManage);

        alerts.MapPost("/{id:guid}/resolve", async (Guid id, AlertActionService actions, HttpContext http, CancellationToken ct) =>
                (await actions.ResolveAsync(id, http.User.Identity!.Name, ct)).NoContent())
            .RequireAuthorization(Perm.AlertsManage);

        alerts.MapPost("/{id:guid}/suppress", async (Guid id, SuppressRequest request, AlertActionService actions, CancellationToken ct) =>
                (await actions.SuppressAsync(id, request.Minutes, ct)).NoContent())
            .RequireAuthorization(Perm.AlertsManage);
    }
}
