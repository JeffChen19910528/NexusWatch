using Microsoft.EntityFrameworkCore;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Api;

public static class EventsApi
{
    public static void MapEventsApi(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/events", async (NexusDbContext db, CancellationToken ct, Guid? deviceId, string? level, string? search, int? page, int? pageSize) =>
        {
            var query = db.DeviceEvents.AsNoTracking().AsQueryable();
            if (deviceId is not null) query = query.Where(e => e.DeviceId == deviceId);
            if (!string.IsNullOrEmpty(level)) query = query.Where(e => e.Level == level);
            if (!string.IsNullOrWhiteSpace(search)) { var like = Paging.Like(search); query = query.Where(e => EF.Functions.ILike(e.Message, like, Paging.LikeEscape) || EF.Functions.ILike(e.Source, like, Paging.LikeEscape)); }
            return Results.Ok(await (from e in query.OrderByDescending(e => e.Timestamp).ThenByDescending(e => e.Id)
                join d in db.Devices on e.DeviceId equals d.Id
                select new { e.Id, e.DeviceId, deviceName = d.Name, e.Source, e.Level, e.Message, e.EventId, e.Timestamp }).ToPagedAsync(page, pageSize, ct));
        }).RequireAuthorization(Perm.Read);
    }
}
