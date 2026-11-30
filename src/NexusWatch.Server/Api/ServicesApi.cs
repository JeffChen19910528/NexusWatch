using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

public sealed record WatchRequest(Guid DeviceId, string Name, bool Watched);

/// <summary>Operating system services reported by agents, and which of them are watched.</summary>
public static class ServicesApi
{
    public static void MapServicesApi(this IEndpointRouteBuilder app)
    {
        var services = app.MapGroup("/api/v1/services").RequireAuthorization(Perm.Read);

        services.MapGet("/", async (NexusDbContext db, AvailabilityQuery availability, CancellationToken ct, Guid? deviceId, bool? watched,
            ServiceState? state, string? search, int? page, int? pageSize) =>
        {
            var query = from s in db.MonitoredServices.AsNoTracking()
                        join d in db.Devices on s.DeviceId equals d.Id
                        select new { s, DeviceName = d.Name };
            if (deviceId is not null) query = query.Where(x => x.s.DeviceId == deviceId);
            if (watched is not null) query = query.Where(x => x.s.IsWatched == watched);
            if (state is not null) query = query.Where(x => x.s.State == state);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var like = Paging.Like(search);
                query = query.Where(x => EF.Functions.ILike(x.s.Name, like, Paging.LikeEscape) || EF.Functions.ILike(x.s.DisplayName, like, Paging.LikeEscape));
            }
            var result = await query.OrderByDescending(x => x.s.IsWatched).ThenBy(x => x.DeviceName).ThenBy(x => x.s.Name).ToPagedAsync(page, pageSize, ct);

            var recent = await availability.Last24HoursAsync(M.ServiceUp,
                result.Items.Where(x => x.s.IsWatched).Select(x => x.s.DeviceId).Distinct().ToArray(), ct);
            return Results.Ok(result.Map(x =>
            {
                var key = SeriesKeys.Service(x.s.Name);
                return (object)new
                {
                    x.s.DeviceId, deviceName = x.DeviceName, x.s.Name, x.s.DisplayName, x.s.State, x.s.StartMode, x.s.Detail,
                    x.s.IsWatched, x.s.CollectedAt, x.s.LastRunningAt, dimensionKey = key,
                    availability24h = x.s.IsWatched && recent.TryGetValue((x.s.DeviceId, key), out var a) ? a : (double?)null,
                };
            }));
        });

        services.MapPut("/watch", async (WatchRequest r, ServiceWatchService watching, CancellationToken ct) =>
                (await watching.SetWatchedAsync(r.DeviceId, r.Name, r.Watched, ct)).NoContent())
            .RequireAuthorization(Perm.DevicesWrite);
    }
}
