using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

/// <summary>Records hypervisor results, whether an agent reported them or the server collected them.</summary>
public sealed class HypervisorStore(NexusDbContext db)
{
    /// <summary>On a failed connection the last known VMs are kept, with their original collection time.</summary>
    public async Task ApplyAsync(Guid deviceId, HypervisorDto dto, DateTimeOffset at, CancellationToken ct)
    {
        var name = StorageText.Clean(dto.Name, 200) ?? "";
        var row = await db.Hypervisors.FirstOrDefaultAsync(h => h.DeviceId == deviceId && h.Provider == dto.Provider && h.Name == name, ct);
        if (row is null) db.Hypervisors.Add(row = new Hypervisor { DeviceId = deviceId, Provider = StorageText.Clean(dto.Provider, 32) ?? "", Name = name });
        row.Connected = dto.Connected;
        row.Diagnostic = dto.Diagnostic is null ? null : Redactor.Redact(StorageText.Clean(dto.Diagnostic, 1000));
        row.CollectedAt = at;
        row.HostCpuUsagePercent = dto.HostCpuUsagePercent;
        row.HostMemoryUsagePercent = dto.HostMemoryUsagePercent;
        row.HostLogicalCores = dto.HostLogicalCores ?? (dto.Connected ? null : row.HostLogicalCores);
        row.HostMemoryBytes = dto.HostMemoryBytes ?? (dto.Connected ? null : row.HostMemoryBytes);
        row.Version = StorageText.Clean(dto.Version, 200) ?? row.Version;
        if (dto.Connected) await ReplaceVirtualMachinesAsync(row.Id, dto.VirtualMachines, at, ct);
    }

    private async Task ReplaceVirtualMachinesAsync(Guid hypervisorId, List<VirtualMachineDto> reported, DateTimeOffset at, CancellationToken ct)
    {
        var existing = await db.VirtualMachines.Where(v => v.HypervisorId == hypervisorId).ToDictionaryAsync(v => v.ExternalId, ct);
        foreach (var vm in reported.DistinctBy(v => v.ExternalId).Take(5000))
        {
            if (!existing.Remove(vm.ExternalId, out var item))
                db.VirtualMachines.Add(item = new VirtualMachine { HypervisorId = hypervisorId, ExternalId = StorageText.Clean(vm.ExternalId, 200) ?? "" });
            item.Name = StorageText.Clean(vm.Name, 256) ?? "";
            item.PowerState = StorageText.Clean(vm.PowerState, 32) ?? "";
            item.AllocatedVcpu = vm.AllocatedVcpu;
            item.AllocatedMemoryBytes = vm.AllocatedMemoryBytes;
            item.CpuUsagePercent = vm.CpuUsagePercent;
            item.CpuUsageMhz = vm.CpuUsageMhz;
            item.GuestMemoryUsedBytes = vm.GuestMemoryUsedBytes;
            item.VirtualDiskCapacityBytes = vm.VirtualDiskCapacityBytes;
            item.NetworkBytesPerSec = vm.NetworkBytesPerSec;
            item.UptimeSeconds = vm.UptimeSeconds;
            item.UnavailableJson = StorageJson.Serialize(vm.Unavailable);
            item.CollectedAt = at;
        }
        db.VirtualMachines.RemoveRange(existing.Values);
    }
}
