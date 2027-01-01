using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed record RelationshipRequest(Guid SourceDeviceId, Guid TargetDeviceId, string Kind);

/// <summary>Devices, the relationships users declared between them, and the VMs collected from hypervisors.</summary>
public sealed class TopologyService(NexusDbContext db, AuditService audit)
{
    public async Task<object> GraphAsync(string? environment, Guid? groupId, CancellationToken ct)
    {
        var devices = await db.Devices.AsNoTracking().Include(d => d.Group).Include(d => d.Tags).AsQueryable()
            .Filter(environment, groupId, null).OrderBy(d => d.Name).Take(1000).ToListAsync(ct);
        var ids = devices.Select(d => d.Id).ToHashSet();
        var shown = ids.ToArray();
        var relationships = await db.DeviceRelationships.AsNoTracking()
            .Where(r => shown.Contains(r.SourceDeviceId) && shown.Contains(r.TargetDeviceId)).ToListAsync(ct);
        var vms = await db.VirtualMachines.AsNoTracking().Include(v => v.Hypervisor).Take(2000).ToListAsync(ct);
        return new
        {
            nodes = devices.Select(d => new
            {
                d.Id, d.Name, d.Type, d.Status, d.Health, d.Hostname, d.IpAddresses, d.Environment, d.Department, d.Location,
                group = d.Group?.Name, tags = d.Tags.Select(t => t.Tag),
            }),
            relationships,
            virtualMachines = vms.Where(v => ids.Contains(v.Hypervisor!.DeviceId)).Select(v => new
            {
                v.Id, v.Name, v.PowerState, hostDeviceId = v.Hypervisor!.DeviceId, hypervisor = v.Hypervisor.Name, origin = "collected", v.CollectedAt,
            }),
        };
    }

    public async Task<(Guid Id, ServiceError? Error)> AddRelationshipAsync(RelationshipRequest r, CancellationToken ct)
    {
        if (r.SourceDeviceId == r.TargetDeviceId || r.Kind is not ("connected_to" or "depends_on" or "hosts"))
            return (default, ServiceError.Invalid("Choose two different devices and a kind of connected_to, depends_on or hosts."));
        if (await db.Devices.CountAsync(d => d.Id == r.SourceDeviceId || d.Id == r.TargetDeviceId, ct) != 2)
            return (default, ServiceError.Invalid("Both devices must exist."));
        if (await db.DeviceRelationships.AnyAsync(x => x.SourceDeviceId == r.SourceDeviceId && x.TargetDeviceId == r.TargetDeviceId && x.Kind == r.Kind, ct))
            return (default, ServiceError.Conflict("The relationship already exists."));
        var item = new DeviceRelationship { SourceDeviceId = r.SourceDeviceId, TargetDeviceId = r.TargetDeviceId, Kind = r.Kind };
        db.DeviceRelationships.Add(item);
        audit.Add("topology.relationship_create", "relationship", item.Id, $"{r.SourceDeviceId} {r.Kind} {r.TargetDeviceId}");
        await db.SaveChangesAsync(ct);
        return (item.Id, null);
    }

    public async Task<ServiceError?> RemoveRelationshipAsync(Guid id, CancellationToken ct)
    {
        var item = await db.DeviceRelationships.FindAsync([id], ct);
        if (item is null) return ServiceError.NotFound;
        db.DeviceRelationships.Remove(item);
        audit.Add("topology.relationship_delete", "relationship", id);
        await db.SaveChangesAsync(ct);
        return null;
    }
}
