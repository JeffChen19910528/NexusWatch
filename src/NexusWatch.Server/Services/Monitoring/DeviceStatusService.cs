using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>Derives online/offline from heartbeats (agent devices) or agentless check results.</summary>
public sealed class DeviceStatusService(
    NexusDbContext db, MetricWriter writer, IRealtimeNotifier realtime, SettingsService settingsService,
    ServerStartTime started, TimeProvider clock)
{
    public async Task RefreshAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var settings = await settingsService.GetAsync(ct);
        var offlineAfter = TimeSpan.FromSeconds(settings.OfflineAfterSeconds);
        // After a restart agents need one window to check in before they can be declared offline.
        var warmingUp = now - started.At < offlineAfter;

        var devices = await db.Devices.Where(d => d.Enabled).ToListAsync(ct);
        var agents = (await db.Agents.AsNoTracking().Where(a => a.RevokedAt == null).ToListAsync(ct)).ToLookup(a => a.DeviceId);
        var probes = (await db.Probes.AsNoTracking().Where(p => p.Enabled && p.LastUp != null).ToListAsync(ct)).ToLookup(p => p.DeviceId);
        var snmp = await db.NetworkDevices.AsNoTracking().Where(n => n.Enabled && n.Reachable != null).ToDictionaryAsync(n => n.DeviceId, ct);

        var changed = new List<MonitoredDevice>();
        var samples = new List<(Guid, bool)>();
        foreach (var device in devices)
        {
            DeviceStatus status;
            var deviceAgents = agents[device.Id].ToList();
            if (deviceAgents.Count > 0)
            {
                var last = deviceAgents.Max(a => a.LastHeartbeat);
                if (last is null) status = DeviceStatus.Unknown;
                else if (now - last <= offlineAfter) { status = DeviceStatus.Online; device.LastSeen = last; }
                else if (warmingUp) continue;
                else status = DeviceStatus.Offline;
            }
            else
            {
                var results = probes[device.Id].Select(p => p.LastUp == true).ToList();
                if (snmp.TryGetValue(device.Id, out var network)) results.Add(network.Reachable == true);
                status = results.Count == 0 ? DeviceStatus.Unknown : results.Any(r => r) ? DeviceStatus.Online : DeviceStatus.Offline;
                if (status == DeviceStatus.Online) device.LastSeen = now;
            }

            if (status != DeviceStatus.Unknown) samples.Add((device.Id, status == DeviceStatus.Online));
            if (device.Status == status) continue;
            if (device.Status != DeviceStatus.Unknown || status == DeviceStatus.Offline)
                db.DeviceEvents.Add(new DeviceEvent
                {
                    DeviceId = device.Id, Source = "NexusWatch", Level = status == DeviceStatus.Offline ? "Error" : "Information",
                    Message = $"Device is {status.ToString().ToLowerInvariant()}", Timestamp = now, SourceKey = $"status:{now.UtcTicks}",
                });
            device.Status = status;
            changed.Add(device);
        }
        await db.SaveChangesAsync(ct);

        foreach (var (id, up) in samples)
            await writer.WriteAsync(id, [MetricSampleDto.Of(M.DeviceUp, up ? 1 : 0, now)], ct);
        foreach (var d in changed)
            await realtime.DeviceChangedAsync(d);
    }
}

public sealed record ServerStartTime(DateTimeOffset At);
