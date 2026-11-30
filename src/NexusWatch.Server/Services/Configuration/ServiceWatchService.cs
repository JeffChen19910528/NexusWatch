using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed class ServiceWatchService(NexusDbContext db, SeriesRetirementService retirement, AuditService audit)
{
    public async Task<ServiceError?> SetWatchedAsync(Guid deviceId, string name, bool watched, CancellationToken ct)
    {
        var item = await db.MonitoredServices.FindAsync([deviceId, name], ct);
        if (item is null) return ServiceError.NotFound;
        item.IsWatched = watched;
        if (!watched) await retirement.RetireAsync(deviceId, "service.", SeriesKeys.Service(name), ct);
        audit.Add(watched ? "service.watch" : "service.unwatch", "service", $"{deviceId}/{name}");
        await db.SaveChangesAsync(ct);
        return null;
    }
}
