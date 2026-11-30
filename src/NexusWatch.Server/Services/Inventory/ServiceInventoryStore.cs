using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed class ServiceInventoryStore(NexusDbContext db)
{
    public async Task ApplyAsync(Guid deviceId, List<ServiceDto> services, DateTimeOffset at, CancellationToken ct)
    {
        var existing = await db.MonitoredServices.Where(s => s.DeviceId == deviceId).ToDictionaryAsync(s => s.Name, ct);
        foreach (var service in services.DistinctBy(s => s.Name))
        {
            var name = StorageText.Clean(service.Name, 256) ?? "";
            if (!existing.Remove(name, out var row))
                db.MonitoredServices.Add(row = new MonitoredService { DeviceId = deviceId, Name = name });
            row.DisplayName = StorageText.Clean(service.DisplayName, 400) ?? name;
            row.State = service.State;
            row.StartMode = StorageText.Clean(service.StartMode, 32);
            row.Detail = StorageText.Clean(service.Detail, 400);
            row.CollectedAt = at;
            if (service.State == ServiceState.Running) row.LastRunningAt = at;
        }
        // A watched service that disappears stays visible, so its absence is not silently forgotten.
        foreach (var gone in existing.Values)
        {
            if (!gone.IsWatched) db.MonitoredServices.Remove(gone);
            else { gone.State = ServiceState.Other; gone.Detail = "Not reported by the latest collection"; gone.CollectedAt = at; }
        }
    }
}
