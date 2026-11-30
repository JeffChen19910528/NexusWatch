using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed class NetworkInterfaceStore(NexusDbContext db)
{
    /// <param name="origin">Who reported the list: "agent" or "snmp".</param>
    public async Task ReplaceAsync(Guid deviceId, List<NetworkInterfaceDto> nics, string origin, DateTimeOffset at, CancellationToken ct)
    {
        var existing = await db.NetworkInterfaces.Where(n => n.DeviceId == deviceId).ToDictionaryAsync(n => n.Name, ct);
        foreach (var nic in nics.DistinctBy(n => n.Name).Take(512))
        {
            var name = StorageText.Clean(nic.Name, 200) ?? "";
            if (!existing.Remove(name, out var row))
                db.NetworkInterfaces.Add(row = new NetworkInterfaceRecord { DeviceId = deviceId, Name = name });
            row.Description = StorageText.Clean(nic.Description, 400);
            row.Status = StorageText.Clean(nic.Status, 32) ?? "";
            row.SpeedBitsPerSec = nic.SpeedBitsPerSec;
            row.MacAddress = StorageText.Clean(nic.MacAddress, 64);
            row.IpAddresses = StorageText.Clean(string.Join(", ", nic.IpAddresses), 1000);
            row.Origin = origin;
            row.CollectedAt = at;
        }
        db.NetworkInterfaces.RemoveRange(existing.Values);
    }
}
