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
        var heartbeats = await LastHeartbeatsAsync(ct);
        var checks = await CheckResultsAsync(ct);

        var changed = new List<MonitoredDevice>();
        var samples = new List<(Guid, MetricSampleDto)>();
        foreach (var device in devices)
        {
            DeviceStatus status;
            if (heartbeats.TryGetValue(device.Id, out var last))
            {
                if (DeviceStatusRules.FromHeartbeat(last, now, offlineAfter, warmingUp) is not { } derived) continue;
                status = derived;
                if (status == DeviceStatus.Online) device.LastSeen = last;
            }
            else
            {
                status = DeviceStatusRules.FromChecks(checks[device.Id].ToList());
                if (status == DeviceStatus.Online) device.LastSeen = now;
            }

            if (status != DeviceStatus.Unknown)
                samples.Add((device.Id, MetricSampleDto.Of(M.DeviceUp, status == DeviceStatus.Online ? 1 : 0, now)));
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

        await writer.WriteManyAsync(samples, ct);
        foreach (var d in changed)
            await realtime.DeviceChangedAsync(d);
    }

    /// <summary>The newest heartbeat of each device that has an active agent; null when none has reported yet.</summary>
    private async Task<Dictionary<Guid, DateTimeOffset?>> LastHeartbeatsAsync(CancellationToken ct) =>
        (await db.Agents.Where(a => a.RevokedAt == null).Select(a => new { a.DeviceId, a.LastHeartbeat }).ToListAsync(ct))
        .GroupBy(a => a.DeviceId).ToDictionary(g => g.Key, g => g.Max(a => a.LastHeartbeat));

    /// <summary>The latest outcome of every endpoint check and SNMP poll, by device.</summary>
    private async Task<ILookup<Guid, bool>> CheckResultsAsync(CancellationToken ct)
    {
        var probes = await db.Probes.Where(p => p.Enabled && p.LastUp != null)
            .Select(p => new { p.DeviceId, Up = p.LastUp == true }).ToListAsync(ct);
        var snmp = await db.NetworkDevices.Where(n => n.Enabled && n.Reachable != null)
            .Select(n => new { n.DeviceId, Up = n.Reachable == true }).ToListAsync(ct);
        return probes.Concat(snmp).ToLookup(r => r.DeviceId, r => r.Up);
    }
}

public sealed record ServerStartTime(DateTimeOffset At);
