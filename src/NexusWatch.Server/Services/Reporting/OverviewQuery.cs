using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>The data behind the overview dashboard. Each section of the response is built by one method.</summary>
public sealed class OverviewQuery(NexusDbContext db, SettingsService settingsService, TimeProvider clock)
{
    private static readonly string[] Wanted =
    [
        M.CpuUsage, M.CpuCores, M.MemTotal, M.MemUsed, M.MemUsage, M.DiskTotal, M.DiskUsed, M.DiskUsage,
        M.NetRxBps, M.NetTxBps, M.IisSiteUp, M.VmUp, M.HypervisorUp,
    ];

    public async Task<object> GetAsync(string? environment, Guid? groupId, Guid? deviceId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var fresh = now.AddSeconds(-(await settingsService.GetAsync(ct)).StaleDataSeconds);
        var devices = await db.Devices.AsNoTracking().Filter(environment, groupId, deviceId).Where(d => d.Enabled).ToListAsync(ct);
        var ids = devices.Select(d => d.Id).ToArray();
        var names = devices.ToDictionary(d => d.Id, d => d.Name);
        var latest = await db.LatestMetrics.AsNoTracking()
            .Where(l => ids.Contains(l.DeviceId) && Wanted.Contains(l.Metric) && l.Timestamp >= fresh).ToListAsync(ct);
        var fleet = new FleetMetrics(latest);

        var alerts = await AlertsAsync(ids, ct);
        var events = await db.DeviceEvents.AsNoTracking().Where(e => ids.Contains(e.DeviceId))
            .OrderByDescending(e => e.Timestamp).Take(10).ToListAsync(ct);

        return new
        {
            generatedAt = now,
            devices = CountDevices(devices),
            alerts,
            cpuPercent = fleet.WeightedAverage(M.CpuUsage, M.CpuCores),
            memoryPercent = fleet.Percentage(M.MemUsed, M.MemTotal),
            storagePercent = fleet.Percentage(M.DiskUsed, M.DiskTotal),
            receiveBytesPerSec = fleet.Sum(M.NetRxBps),
            transmitBytesPerSec = fleet.Sum(M.NetTxBps),
            iis = SummarizeIis(fleet),
            virtualization = SummarizeVirtualization(fleet),
            topCpu = Top(fleet, M.CpuUsage, names),
            topMemory = Top(fleet, M.MemUsage, names),
            topDisk = Top(fleet, M.DiskUsage, names),
            recentEvents = events.Select(e => new { e.Id, e.DeviceId, deviceName = names[e.DeviceId], e.Level, e.Source, e.Message, e.Timestamp }),
            health = devices.OrderByDescending(d => d.Health == HealthStatus.Offline ? 4 : (int)d.Health).ThenBy(d => d.Name).Take(15)
                .Select(d => new { d.Id, d.Name, d.Status, d.Health, d.Environment, d.LastSeen }),
        };
    }

    private static object CountDevices(List<MonitoredDevice> devices) => new
    {
        total = devices.Count,
        online = devices.Count(d => d.Status == DeviceStatus.Online),
        offline = devices.Count(d => d.Status == DeviceStatus.Offline),
        unknown = devices.Count(d => d.Status == DeviceStatus.Unknown),
    };

    /// <summary>Open alerts: counted by the database, with only the ten shown ones loaded.</summary>
    private async Task<object> AlertsAsync(Guid[] deviceIds, CancellationToken ct)
    {
        var open = db.Alerts.AsNoTracking().Where(a =>
            deviceIds.Contains(a.DeviceId) && (a.Status == AlertStatus.Triggered || a.Status == AlertStatus.Acknowledged));
        var counts = await open.GroupBy(a => a.Severity).Select(g => new { Severity = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Severity, x => x.Count, ct);
        var shown = await open.Include(a => a.Device).OrderByDescending(a => a.Severity).ThenByDescending(a => a.TriggeredAt)
            .Take(10).ToListAsync(ct);
        return new
        {
            critical = counts.GetValueOrDefault(Severity.Critical),
            warning = counts.GetValueOrDefault(Severity.Warning),
            information = counts.GetValueOrDefault(Severity.Information),
            items = shown.Select(a => new { a.Id, a.DeviceId, deviceName = a.Device!.Name, a.Severity, a.Status, a.Message, a.TriggeredAt }),
        };
    }

    private static object? SummarizeIis(FleetMetrics fleet)
    {
        var sites = fleet.Series(M.IisSiteUp);
        return sites.Count == 0 ? null : new { up = sites.Count(s => s.Value >= 1), total = sites.Count };
    }

    private static object? SummarizeVirtualization(FleetMetrics fleet)
    {
        var vms = fleet.Series(M.VmUp);
        var hypervisors = fleet.Series(M.HypervisorUp);
        return vms.Count == 0 && hypervisors.Count == 0 ? null : new
        {
            poweredOn = vms.Count(v => v.Value >= 1), totalVms = vms.Count,
            hypervisorsConnected = hypervisors.Count(h => h.Value >= 1), totalHypervisors = hypervisors.Count,
        };
    }

    /// <summary>The five devices with the highest value, each represented by its worst series.</summary>
    private static object[] Top(FleetMetrics fleet, string metric, Dictionary<Guid, string> names) =>
        fleet.Series(metric).GroupBy(l => l.DeviceId)
            .Select(g => g.MaxBy(x => x.Value)!).OrderByDescending(x => x.Value).Take(5)
            .Select(x => (object)new
            {
                x.DeviceId, deviceName = names[x.DeviceId], percent = x.Value, at = x.Timestamp,
                detail = string.Join(", ", DimensionKey.Parse(x.DimensionKey).Values),
            })
            .ToArray();
}
