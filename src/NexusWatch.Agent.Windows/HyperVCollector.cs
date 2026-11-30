using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Options;
using NexusWatch.Agent.Core;
using NexusWatch.Contracts;
using NexusWatch.Monitoring;

namespace NexusWatch.Agent.Windows;

/// <param name="EnabledState">Msvm_SummaryInformation: 2 running, 3 off, others are transitional or paused.</param>
public sealed record HyperVVm(string Id, string Name, int EnabledState, int? Processors, int? ProcessorLoad, ulong? AssignedMemoryMb, ulong? UptimeMs);

public interface IHyperVSource
{
    /// <summary>Throws ManagementException with InvalidNamespace when the Hyper-V role is absent.</summary>
    List<HyperVVm> ReadVirtualMachines();
}

public sealed class WmiHyperVSource : IHyperVSource
{
    private const string Scope = @"root\virtualization\v2";

    public List<HyperVVm> ReadVirtualMachines()
    {
        using var services = new ManagementClass(Scope, "Msvm_VirtualSystemManagementService", null);
        using var instances = services.GetInstances();
        using var service = instances.Cast<ManagementObject>().FirstOrDefault()
                            ?? throw new UnauthorizedAccessException("The Hyper-V management service is not visible to this account.");
        using var input = service.GetMethodParameters("GetSummaryInformation");
        // 0 Name (GUID), 1 ElementName, 4 processors, 100 EnabledState, 101 ProcessorLoad, 103 MemoryUsage (MB), 105 UpTime (ms)
        input["RequestedInformation"] = new uint[] { 0, 1, 4, 100, 101, 103, 105 };
        using var output = service.InvokeMethod("GetSummaryInformation", input, null);
        var code = Convert.ToUInt32(output["ReturnValue"]);
        if (code != 0) throw new InvalidOperationException($"Hyper-V GetSummaryInformation returned {code}.");

        return ((ManagementBaseObject[]?)output["SummaryInformation"] ?? [])
            .Select(s => new HyperVVm((string)s["Name"], (string)s["ElementName"], Convert.ToInt32(s["EnabledState"]),
                s["NumberOfProcessors"] is { } n ? Convert.ToInt32(n) : null,
                s["ProcessorLoad"] is { } l ? Convert.ToInt32(l) : null,
                s["MemoryUsage"] is { } m ? Convert.ToUInt64(m) : null,
                s["UpTime"] is { } u ? Convert.ToUInt64(u) : null))
            .ToList();
    }
}

/// <summary>Read-only Hyper-V inventory. Requires membership of "Hyper-V Administrators" on a Hyper-V host.</summary>
public sealed class HyperVCollector(IHyperVSource source, IOptions<AgentOptions> options, TimeProvider clock) : IVirtualMachineCollector
{
    public string Name => "hyperv";
    public TimeSpan? MinimumInterval => TimeSpan.FromSeconds(55);

    public Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken cancellationToken)
    {
        if (!options.Value.HyperVEnabled)
            return Task.FromResult(CollectionResult.Failed(CollectorState.NotConfigured, "Hyper-V monitoring is disabled in the agent configuration."));
        List<HyperVVm> machines;
        try { machines = source.ReadVirtualMachines(); }
        catch (ManagementException ex) when (ex.ErrorCode is ManagementStatus.InvalidNamespace or ManagementStatus.InvalidClass or ManagementStatus.NotFound)
        {
            return Task.FromResult(CollectionResult.Failed(CollectorState.Unsupported, "The Hyper-V role is not installed on this host."));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException
                                   || ex is ManagementException { ErrorCode: ManagementStatus.AccessDenied })
        {
            return Task.FromResult(CollectionResult.Failed(CollectorState.PermissionDenied,
                $"Access to Hyper-V is denied. Add the agent account to the 'Hyper-V Administrators' group. {ex.Message}"));
        }
        catch (Exception ex) when (ex is ManagementException or COMException)
        {
            return Task.FromResult(CollectionResult.Failed(CollectorState.Error, ex.Message));
        }

        var at = clock.GetUtcNow();
        var hypervisor = new HypervisorDto("hyperv", Environment.MachineName, true, null, null, null, Environment.ProcessorCount, null, null,
            machines.Select(Map).ToList());
        var result = new CollectionResult { Inventory = new InventoryDto { Hypervisors = [hypervisor] } };
        result.Samples.AddRange(HypervisorSamples.From(hypervisor, at));
        result.Missing(M.HostCpuUsage, CollectorState.Unsupported,
            "Host utilisation is reported by this agent's system collector, not by the Hyper-V adapter.");
        return Task.FromResult(result);
    }

    public static VirtualMachineDto Map(HyperVVm vm)
    {
        var running = vm.EnabledState == 2;
        var unavailable = new List<UnavailableMetricDto>
        {
            new(M.VmMemUsed, CollectorState.Unsupported, "Hyper-V reports memory assigned to the VM, not what the guest consumes."),
            new(M.VmDiskCapacity, CollectorState.Unsupported, "The V1 Hyper-V adapter does not query virtual disk capacity."),
            new(M.VmNetBps, CollectorState.Unsupported, "The V1 Hyper-V adapter does not query virtual network throughput."),
        };
        double? load = running && vm.ProcessorLoad is >= 0 and <= 100 ? vm.ProcessorLoad : null;
        if (load is null) unavailable.Add(new(M.VmCpuUsage, CollectorState.Unsupported, running ? "No processor load was returned." : "VM is not running."));
        return new VirtualMachineDto(vm.Id, vm.Name, vm.EnabledState switch { 2 => "Running", 3 => "Off", _ => $"State {vm.EnabledState}" },
            vm.Processors, running && vm.AssignedMemoryMb is { } mb ? (long)mb * 1024 * 1024 : null, load, null, null, null, null,
            running && vm.UptimeMs is { } ms ? (long)(ms / 1000) : null, unavailable);
    }
}
