using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>Recalculates each device's health from its status and open alerts.</summary>
public sealed class DeviceHealthService(NexusDbContext db, IRealtimeNotifier realtime)
{
    public async Task UpdateAsync(CancellationToken ct)
    {
        var open = (await db.Alerts.AsNoTracking()
                .Where(a => a.Status == AlertStatus.Triggered || a.Status == AlertStatus.Acknowledged)
                .Select(a => new { a.DeviceId, a.Severity }).ToListAsync(ct))
            .ToLookup(a => a.DeviceId, a => a.Severity);
        var devices = await db.Devices.ToListAsync(ct);
        var changed = new List<MonitoredDevice>();
        foreach (var device in devices)
        {
            var health = HealthCalculator.Calculate(device.Status, open[device.Id]);
            if (health == device.Health) continue;
            device.Health = health;
            changed.Add(device);
        }
        await db.SaveChangesAsync(ct);
        foreach (var device in changed) await realtime.DeviceChangedAsync(device);
    }
}
