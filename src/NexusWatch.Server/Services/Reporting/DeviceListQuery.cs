using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed record DeviceListFilter(
    string? Search, DeviceStatus? Status, HealthStatus? Health, DeviceType? Type, string? Environment, Guid? GroupId,
    string? Tag, string? Sort, bool Descending, int? Page, int? PageSize);

public sealed record DeviceSummary(
    MonitoredDevice Device, double? CpuPercent, double? MemoryPercent, double? MaxDiskPercent,
    double? ReceiveBytesPerSec, double? TransmitBytesPerSec, DateTimeOffset? MetricsAt);

/// <summary>The searchable device list with each device's current headline metrics.</summary>
public sealed class DeviceListQuery(NexusDbContext db, SettingsService settings, TimeProvider clock)
{
    private static readonly string[] SummaryMetrics = [M.CpuUsage, M.MemUsage, M.DiskUsage, M.NetRxBps, M.NetTxBps];

    public async Task<PagedResult<DeviceSummary>> GetAsync(DeviceListFilter filter, CancellationToken ct)
    {
        var query = Sorted(Filtered(filter), filter.Sort, filter.Descending).ThenBy(d => d.Id);
        var page = await query.ToPagedAsync(filter.Page, filter.PageSize, ct);

        var ids = page.Items.Select(d => d.Id).ToArray();
        var fresh = clock.GetUtcNow().AddSeconds(-(await settings.GetAsync(ct)).StaleDataSeconds);
        var latest = (await db.LatestMetrics.AsNoTracking()
                .Where(l => ids.Contains(l.DeviceId) && SummaryMetrics.Contains(l.Metric) && l.Timestamp >= fresh).ToListAsync(ct))
            .ToLookup(l => l.DeviceId);

        return page.Map(d => Summarize(d, latest[d.Id].ToList()));
    }

    private IQueryable<MonitoredDevice> Filtered(DeviceListFilter f)
    {
        var query = db.Devices.AsNoTracking().Include(d => d.Tags).Include(d => d.Group).AsQueryable().Filter(f.Environment, f.GroupId, null);
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var like = Paging.Like(f.Search.Trim());
            query = query.Where(d => EF.Functions.ILike(d.Name, like, Paging.LikeEscape) || EF.Functions.ILike(d.Hostname ?? "", like, Paging.LikeEscape)
                                     || EF.Functions.ILike(d.IpAddresses ?? "", like, Paging.LikeEscape));
        }
        if (f.Status is { } status) query = query.Where(d => d.Status == status);
        if (f.Health is { } health) query = query.Where(d => d.Health == health);
        if (f.Type is { } type) query = query.Where(d => d.Type == type);
        if (!string.IsNullOrEmpty(f.Tag)) query = query.Where(d => d.Tags.Any(t => t.Tag == f.Tag));
        return query;
    }

    private static IOrderedQueryable<MonitoredDevice> Sorted(IQueryable<MonitoredDevice> query, string? sort, bool desc) => sort switch
    {
        "status" => desc ? query.OrderByDescending(d => d.Status) : query.OrderBy(d => d.Status),
        "health" => desc ? query.OrderByDescending(d => d.Health) : query.OrderBy(d => d.Health),
        "environment" => desc ? query.OrderByDescending(d => d.Environment) : query.OrderBy(d => d.Environment),
        "lastSeen" => desc ? query.OrderByDescending(d => d.LastSeen) : query.OrderBy(d => d.LastSeen),
        _ => desc ? query.OrderByDescending(d => d.Name) : query.OrderBy(d => d.Name),
    };

    private static DeviceSummary Summarize(MonitoredDevice device, List<LatestMetric> metrics)
    {
        double? Value(string name) => metrics.FirstOrDefault(x => x.Metric == name)?.Value;
        double? Total(string name) => metrics.Any(x => x.Metric == name) ? metrics.Where(x => x.Metric == name).Sum(x => x.Value) : null;
        var disks = metrics.Where(x => x.Metric == M.DiskUsage).ToList();
        return new DeviceSummary(device, Value(M.CpuUsage), Value(M.MemUsage), disks.Count > 0 ? disks.Max(x => x.Value) : null,
            Total(M.NetRxBps), Total(M.NetTxBps), metrics.Count > 0 ? metrics.Max(x => x.Timestamp) : null);
    }
}
