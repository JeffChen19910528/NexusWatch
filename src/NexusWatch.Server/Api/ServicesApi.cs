using NexusWatch.Contracts;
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

        services.MapGet("/", async (ServiceListQuery list, CancellationToken ct, Guid? deviceId, bool? watched,
                ServiceState? state, string? search, int? page, int? pageSize) =>
            Results.Ok(await list.GetAsync(new ServiceListFilter(deviceId, watched, state, search, page, pageSize), ct)));

        services.MapPut("/watch", async (WatchRequest r, ServiceWatchService watching, CancellationToken ct) =>
                (await watching.SetWatchedAsync(r.DeviceId, r.Name, r.Watched, ct)).NoContent())
            .RequireAuthorization(Perm.DevicesWrite);
    }
}
