using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed record ServiceListFilter(
    Guid? DeviceId, bool? Watched, ServiceState? State, string? Search, int? Page, int? PageSize);

/// <summary>The searchable service list, with the recent availability of watched services.</summary>
public sealed class ServiceListQuery(NexusDbContext db, AvailabilityQuery availability)
{
    public async Task<PagedResult<object>> GetAsync(ServiceListFilter filter, CancellationToken ct)
    {
        var query = from s in db.MonitoredServices.AsNoTracking()
                    join d in db.Devices on s.DeviceId equals d.Id
                    select new { s, DeviceName = d.Name };
        if (filter.DeviceId is not null) query = query.Where(x => x.s.DeviceId == filter.DeviceId);
        if (filter.Watched is not null) query = query.Where(x => x.s.IsWatched == filter.Watched);
        if (filter.State is not null) query = query.Where(x => x.s.State == filter.State);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var like = Paging.Like(filter.Search);
            query = query.Where(x => EF.Functions.ILike(x.s.Name, like, Paging.LikeEscape) || EF.Functions.ILike(x.s.DisplayName, like, Paging.LikeEscape));
        }
        var result = await query.OrderByDescending(x => x.s.IsWatched).ThenBy(x => x.DeviceName).ThenBy(x => x.s.Name)
            .ToPagedAsync(filter.Page, filter.PageSize, ct);

        var recent = await availability.Last24HoursAsync(M.ServiceUp,
            result.Items.Where(x => x.s.IsWatched).Select(x => x.s.DeviceId).Distinct().ToArray(), ct);
        return result.Map(x =>
        {
            var key = SeriesKeys.Service(x.s.Name);
            return (object)new
            {
                x.s.DeviceId, deviceName = x.DeviceName, x.s.Name, x.s.DisplayName, x.s.State, x.s.StartMode, x.s.Detail,
                x.s.IsWatched, x.s.CollectedAt, x.s.LastRunningAt, dimensionKey = key,
                availability24h = x.s.IsWatched && recent.TryGetValue((x.s.DeviceId, key), out var a) ? a : (double?)null,
            };
        });
    }
}
