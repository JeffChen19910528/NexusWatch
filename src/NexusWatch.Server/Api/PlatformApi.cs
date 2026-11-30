using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

/// <summary>Platform settings, the audit log and each user's dashboard layout.</summary>
public static class PlatformApi
{
    public static void MapPlatformApi(this IEndpointRouteBuilder app)
    {
        var read = app.MapGroup("/api/v1").RequireAuthorization(Perm.Read);
        MapSettings(read);
        MapAuditLog(read);
        MapDashboardLayout(read);
    }

    private static void MapSettings(RouteGroupBuilder read)
    {
        read.MapGet("/settings", async (SettingsService settings, CancellationToken ct) => Results.Ok(new
        {
            values = await settings.GetAsync(ct),
            ranges = PlatformSettings.Ranges.ToDictionary(r => char.ToLowerInvariant(r.Key[0]) + r.Key[1..], r => new { r.Value.Min, r.Value.Max }),
        }));

        read.MapPut("/settings", async (Dictionary<string, int> changes, SettingsService settings, NexusDbContext db, AuditService audit, CancellationToken ct) =>
        {
            var (applied, error) = await settings.ApplyAsync(changes, ct);
            if (error is not null) return error.ToProblem();
            audit.Add("settings.update", "settings", detail: applied);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Perm.SettingsManage);
    }

    private static void MapAuditLog(RouteGroupBuilder read) =>
        read.MapGet("/audit-logs", async (NexusDbContext db, CancellationToken ct, string? actor, string? action, bool? success, int? page, int? pageSize) =>
        {
            var query = db.AuditLogs.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(actor)) { var like = Paging.Like(actor); query = query.Where(a => EF.Functions.ILike(a.Actor, like, Paging.LikeEscape)); }
            if (!string.IsNullOrWhiteSpace(action)) { var like = Paging.Like(action); query = query.Where(a => EF.Functions.ILike(a.Action, like, Paging.LikeEscape)); }
            if (success is not null) query = query.Where(a => a.Success == success);
            return Results.Ok(await query.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).ToPagedAsync(page, pageSize, ct));
        }).RequireAuthorization(Perm.AuditRead);

    private static void MapDashboardLayout(RouteGroupBuilder read)
    {
        static string UserId(HttpContext http) => http.User.FindFirst(ClaimTypes.NameIdentifier)!.Value;

        read.MapGet("/dashboard-layout", async (HttpContext http, NexusDbContext db, CancellationToken ct) =>
        {
            var layout = await db.DashboardLayouts.FindAsync([UserId(http)], ct);
            return Results.Content(layout?.LayoutJson ?? "{}", "application/json");
        });

        read.MapPut("/dashboard-layout", async (JsonElement body, HttpContext http, NexusDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var json = body.GetRawText();
            if (body.ValueKind != JsonValueKind.Object || json.Length > 8000)
                return EndpointExtensions.Invalid("The layout must be a JSON object smaller than 8 KB.");
            var userId = UserId(http);
            var layout = await db.DashboardLayouts.FindAsync([userId], ct);
            if (layout is null) db.DashboardLayouts.Add(layout = new DashboardLayout { UserId = userId });
            layout.LayoutJson = json;
            layout.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }
}
