using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public static class SnapshotKinds
{
    public const string System = "system";
    public const string Disks = "disks";
    public const string Interfaces = "interfaces";
    public const string Processes = "processes";
    public const string Services = "services";
    public const string Iis = "iis";
    public const string Hypervisors = "hypervisors";
}

public sealed class DeviceSnapshotStore(NexusDbContext db)
{
    /// <returns>False when a newer snapshot of this kind is already stored.</returns>
    public async Task<bool> TryStoreAsync<T>(Guid deviceId, string kind, T content, DateTimeOffset at, CancellationToken ct)
    {
        var row = await db.DeviceSnapshots.FindAsync([deviceId, kind], ct);
        if (row is not null && row.CollectedAt > at) return false;
        if (row is null) db.DeviceSnapshots.Add(row = new DeviceSnapshot { DeviceId = deviceId, Kind = kind });
        row.Json = StorageJson.Serialize(content);
        row.CollectedAt = at;
        return true;
    }
}
