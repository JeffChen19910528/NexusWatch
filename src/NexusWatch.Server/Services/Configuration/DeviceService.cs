using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed record DeviceRequest(
    string Name, DeviceType Type, string? Hostname, string? IpAddresses, string? Environment, string? Department,
    string? Location, string? Description, Guid? GroupId, List<string>? Tags, bool Enabled = true, DateTimeOffset? SuppressedUntil = null);

public sealed class DeviceService(NexusDbContext db, AuditService audit, TimeProvider clock)
{
    public async Task<(Guid Id, ServiceError? Error)> CreateAsync(DeviceRequest request, CancellationToken ct)
    {
        var device = new MonitoredDevice { CreatedAt = clock.GetUtcNow() };
        if (await ApplyAsync(device, request, ct) is { } error) return (default, error);
        db.Devices.Add(device);
        audit.Add("device.create", "device", device.Id, device.Name);
        await db.SaveChangesAsync(ct);
        return (device.Id, null);
    }

    public async Task<ServiceError?> UpdateAsync(Guid id, DeviceRequest request, CancellationToken ct)
    {
        var device = await db.Devices.Include(d => d.Tags).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (device is null) return ServiceError.NotFound;
        if (await ApplyAsync(device, request, ct) is { } error) return error;
        audit.Add("device.update", "device", id, $"{device.Name} enabled={device.Enabled} suppressedUntil={device.SuppressedUntil:u}");
        await db.SaveChangesAsync(ct);
        return null;
    }

    private async Task<ServiceError?> ApplyAsync(MonitoredDevice device, DeviceRequest r, CancellationToken ct)
    {
        if (r.GroupId is { } g && !await db.DeviceGroups.AnyAsync(x => x.Id == g, ct))
            return ServiceError.Invalid("The device group does not exist.");
        device.Name = r.Name.Trim();
        device.Type = r.Type;
        device.Hostname = r.Hostname;
        device.IpAddresses = r.IpAddresses;
        device.Environment = r.Environment;
        device.Department = r.Department;
        device.Location = r.Location;
        device.Description = r.Description;
        device.GroupId = r.GroupId;
        device.Enabled = r.Enabled;
        device.SuppressedUntil = r.SuppressedUntil;
        ReplaceTags(device, r.Tags);
        return null;
    }

    private static void ReplaceTags(MonitoredDevice device, List<string>? requested)
    {
        var tags = (requested ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        device.Tags.RemoveAll(t => !tags.Contains(t.Tag));
        foreach (var tag in tags.Where(t => device.Tags.All(x => x.Tag != t)))
            device.Tags.Add(new DeviceTag { DeviceId = device.Id, Tag = tag });
    }
}
