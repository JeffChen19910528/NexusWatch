using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed class IisInventoryStore(NexusDbContext db)
{
    public async Task ApplyAsync(Guid deviceId, IisInventoryDto iis, DateTimeOffset at, CancellationToken ct)
    {
        await ApplySitesAsync(deviceId, iis.Sites, at, ct);
        await ApplyPoolsAsync(deviceId, iis.ApplicationPools, at, ct);
    }

    private async Task ApplySitesAsync(Guid deviceId, List<IisSiteDto> reported, DateTimeOffset at, CancellationToken ct)
    {
        var existing = await db.IisWebsites.Where(s => s.DeviceId == deviceId).ToDictionaryAsync(s => s.Name, ct);
        foreach (var site in reported.DistinctBy(s => s.Name).Take(500))
        {
            var name = StorageText.Clean(site.Name, 256) ?? "";
            if (!existing.Remove(name, out var row)) db.IisWebsites.Add(row = new IisWebsite { DeviceId = deviceId, Name = name });
            row.SiteId = site.Id;
            row.State = StorageText.Clean(site.State, 32) ?? "Unknown";
            row.BindingsJson = site.Bindings is null ? null : StorageJson.Serialize(site.Bindings);
            row.ApplicationPool = StorageText.Clean(site.ApplicationPool, 256);
            row.CollectedAt = at;
        }
        db.IisWebsites.RemoveRange(existing.Values);
    }

    private async Task ApplyPoolsAsync(Guid deviceId, List<IisAppPoolDto> reported, DateTimeOffset at, CancellationToken ct)
    {
        var existing = await db.IisApplicationPools.Where(s => s.DeviceId == deviceId).ToDictionaryAsync(s => s.Name, ct);
        foreach (var pool in reported.DistinctBy(s => s.Name).Take(500))
        {
            var name = StorageText.Clean(pool.Name, 256) ?? "";
            if (!existing.Remove(name, out var row))
                db.IisApplicationPools.Add(row = new IisApplicationPool { DeviceId = deviceId, Name = name });
            row.State = StorageText.Clean(pool.State, 32) ?? "Unknown";
            row.IdentityType = StorageText.Clean(pool.IdentityType, 64);
            row.IdentityUser = StorageText.Clean(pool.IdentityUser, 256);
            row.RuntimeVersion = StorageText.Clean(pool.RuntimeVersion, 64);
            row.PipelineMode = StorageText.Clean(pool.PipelineMode, 32);
            row.WorkersJson = StorageJson.Serialize(pool.Workers);
            row.CollectedAt = at;
        }
        db.IisApplicationPools.RemoveRange(existing.Values);
    }
}
