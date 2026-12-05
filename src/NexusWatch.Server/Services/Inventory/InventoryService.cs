using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>
/// Applies an agent's latest-state snapshots by handing each part to its store. Each kind ignores data older
/// than what is already recorded.
/// </summary>
public sealed class InventoryService(
    NexusDbContext db, DeviceSnapshotStore snapshots, NetworkInterfaceStore interfaces, ServiceInventoryStore services,
    IisInventoryStore iisStore, HypervisorStore hypervisorStore, DeviceEventStore events, TimeProvider clock)
{
    public async Task ApplyAsync(Guid deviceId, InventoryDto inventory, CancellationToken ct)
    {
        var at = inventory.CollectedAt.ToUniversalTime();
        if (at > clock.GetUtcNow().AddMinutes(5)) return;

        // Some stores write immediately and others on save; the batch is applied as a whole.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        Task<bool> Accept<T>(string kind, T content) => snapshots.TryStoreAsync(deviceId, kind, content, at, ct);

        if (inventory.System is { } system && await Accept(SnapshotKinds.System, system))
            await ApplySystemAsync(deviceId, system, ct);

        if (inventory.Disks is { } disks)
            await Accept(SnapshotKinds.Disks, disks);

        if (inventory.NetworkInterfaces is { } nics && await Accept(SnapshotKinds.Interfaces, nics.Count))
            await interfaces.ReplaceAsync(deviceId, nics, "agent", at, ct);

        if (inventory.Processes is { } processes)
            await Accept(SnapshotKinds.Processes, processes.Take(ProtocolLimits.MaxProcesses));

        if (inventory.Services is { } reported && await Accept(SnapshotKinds.Services, reported.Count))
            await services.ApplyAsync(deviceId, reported.Take(ProtocolLimits.MaxServices).ToList(), at, ct);

        if (inventory.Iis is { } iis && await Accept(SnapshotKinds.Iis, new { iis.Installed, iis.ServerStatus }))
            await iisStore.ApplyAsync(deviceId, iis, at, ct);

        if (inventory.Hypervisors is { } hypervisors && await Accept(SnapshotKinds.Hypervisors, hypervisors.Count))
            foreach (var hypervisor in hypervisors) await hypervisorStore.ApplyAsync(deviceId, hypervisor, at, ct);

        await db.SaveChangesAsync(ct);
        await events.InsertAsync(deviceId, inventory.Events ?? [], ct);
        await transaction.CommitAsync(ct);
    }

    private async Task ApplySystemAsync(Guid deviceId, SystemInfoDto system, CancellationToken ct)
    {
        var device = await db.Devices.FirstAsync(d => d.Id == deviceId, ct);
        device.Hostname = StorageText.Clean(system.Hostname, 255);
        device.OsDescription = StorageText.Clean($"{system.OsDescription} ({system.OsVersion}, {system.Architecture})", 400);
        device.IpAddresses = StorageText.Clean(string.Join(", ", system.IpAddresses), 1000);
    }
}
