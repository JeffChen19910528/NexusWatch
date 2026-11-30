using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Monitoring;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

/// <summary>SNMP polling of network devices. Targets are identified by device id.</summary>
public sealed class SnmpPollCheck(
    NexusDbContext db, ISnmpClient snmp, SnmpState state, SecretProtector protector, NetworkInterfaceStore interfaces,
    MetricWriter writer, TimeProvider clock) : IAgentlessCheck
{
    public async Task<List<Guid>> FindDueAsync(DateTimeOffset now, CancellationToken ct) =>
        (await db.NetworkDevices.AsNoTracking().Where(p => p.Enabled && p.Device!.Enabled)
            .Select(p => new { p.DeviceId, p.LastPolled, p.IntervalSeconds }).ToListAsync(ct))
        .Where(p => Schedule.IsDue(p.LastPolled, p.IntervalSeconds, now)).Select(p => p.DeviceId).ToList();

    public async Task RunAsync(Guid targetId, CancellationToken ct)
    {
        var device = await db.NetworkDevices.FirstOrDefaultAsync(n => n.DeviceId == targetId, ct);
        if (device is null) return;

        var (snapshot, error) = await ReadAsync(device, ct);
        var at = clock.GetUtcNow();
        device.LastPolled = at;
        device.Reachable = snapshot is not null;
        device.Diagnostic = error ?? (snapshot!.Unavailable.Count > 0 ? string.Join(" ", snapshot.Unavailable.Select(u => u.Message)) : null);
        if (snapshot is not null) device.SystemDescription = snapshot.SystemDescription;
        await db.SaveChangesAsync(ct);

        if (snapshot is null)
        {
            state.Forget(targetId);
            await writer.WriteAsync(targetId, [MetricSampleDto.Of(M.SnmpUp, 0, at)], ct);
            return;
        }

        var previous = state.Exchange(targetId, snapshot);
        await interfaces.ReplaceAsync(targetId, snapshot.Interfaces
            .Select(i => new NetworkInterfaceDto(i.Name, null, i.Up ? "Up" : "Down", i.SpeedBitsPerSec, null, [])).ToList(), "snmp", at, ct);
        await db.SaveChangesAsync(ct);
        await writer.WriteAsync(targetId, SnmpRates.ToSamples(snapshot, previous), ct);
    }

    private async Task<(SnmpSnapshot? Snapshot, string? Error)> ReadAsync(NetworkDevice device, CancellationToken ct)
    {
        try
        {
            var target = new SnmpTarget(device.Address, device.Port, device.Version, device.AllowLegacyV2c,
                device.Username, device.AuthProtocol, protector.Unprotect(device.ProtectedAuthPassword), device.PrivacyProtocol,
                protector.Unprotect(device.ProtectedPrivacyPassword), protector.Unprotect(device.ProtectedCommunity),
                device.TimeoutMs, device.Retries);
            return (await snmp.ReadAsync(target, ct), null);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return (null, Redactor.Redact(ex.GetBaseException().Message));
        }
    }
}
