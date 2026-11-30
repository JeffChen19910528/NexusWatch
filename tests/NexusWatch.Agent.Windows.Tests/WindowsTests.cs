using System.Diagnostics;
using System.Management;
using Microsoft.Extensions.Options;
using NexusWatch.Agent.Core;
using NexusWatch.Agent.Windows;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Windows.Tests;

/// <summary>Real collectors on this machine, compared with independent Windows sources. No elevation required.</summary>
public class WindowsAccuracyTests
{
    private static CollectionContext Context(params string[] watched) => new(new AgentPolicy(30, null, [.. watched]));

    private static double Value(CollectionResult r, string metric, string? dimension = null) => r.Samples
        .Single(s => s.Metric == metric && (dimension is null || s.Dimensions!.ContainsValue(dimension))).Value;

    private static Dictionary<string, object> Cim(string query)
    {
        using var searcher = new ManagementObjectSearcher(query);
        var item = searcher.Get().Cast<ManagementObject>().First();
        return item.Properties.Cast<PropertyData>().ToDictionary(p => p.Name, p => p.Value);
    }

    [Fact]
    public async Task Memory_matches_cim()
    {
        using var collector = new WindowsSystemCollector(TimeProvider.System);
        var result = await collector.CollectAsync(Context(), default);
        var os = Cim("SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem");
        Assert.Equal(Convert.ToDouble(os["TotalVisibleMemorySize"]) * 1024, Value(result, M.MemTotal));
        var free = Convert.ToDouble(os["FreePhysicalMemory"]) * 1024;
        Assert.InRange(Value(result, M.MemAvailable), free - 1.5e9, free + 1.5e9);
        Assert.Equal(Value(result, M.MemTotal), Value(result, M.MemUsed) + Value(result, M.MemAvailable));
    }

    [Fact]
    public async Task Cpu_counts_uptime_and_process_totals_are_plausible_and_exact_where_possible()
    {
        using var collector = new WindowsSystemCollector(TimeProvider.System);
        var result = await collector.CollectAsync(Context(), default);
        Assert.InRange(Value(result, M.CpuUsage), 0, 100);
        Assert.Equal(Environment.ProcessorCount, Value(result, M.CpuCores));
        Assert.InRange(Value(result, M.Uptime), Environment.TickCount64 / 1000.0 - 10, Environment.TickCount64 / 1000.0 + 1);
        var processes = Process.GetProcesses().Length;
        Assert.InRange(Value(result, M.ProcessCount), processes * 0.8, processes * 1.2);
        Assert.NotNull(result.Inventory.System!.CpuModel);
    }

    [Fact]
    public async Task Cpu_utilisation_tracks_an_artificial_load()
    {
        using var collector = new WindowsSystemCollector(TimeProvider.System);
        await collector.CollectAsync(Context(), default);
        using var stop = new CancellationTokenSource();
        var threads = Enumerable.Range(0, Environment.ProcessorCount).Select(_ =>
        {
            var t = new Thread(() => { while (!stop.IsCancellationRequested) { } }) { IsBackground = true };
            t.Start();
            return t;
        }).ToList();
        await Task.Delay(500);
        await collector.CollectAsync(Context(), default); // start a fresh interval under load
        await Task.Delay(2000);
        var loaded = Value(await collector.CollectAsync(Context(), default), M.CpuUsage);
        stop.Cancel();
        threads.ForEach(t => t.Join());
        Assert.InRange(loaded, 70, 100);
    }

    [Fact]
    public async Task Disk_capacity_matches_cim_for_every_fixed_volume()
    {
        using var collector = new WindowsDiskCollector(TimeProvider.System);
        var result = await collector.CollectAsync(Context(), default);
        using var searcher = new ManagementObjectSearcher("SELECT DeviceID, Size, FreeSpace FROM Win32_LogicalDisk WHERE DriveType = 3");
        var checkedVolumes = 0;
        foreach (ManagementObject disk in searcher.Get())
        {
            if (disk["Size"] is null) continue;
            var id = (string)disk["DeviceID"];
            Assert.Equal(Convert.ToDouble(disk["Size"]), Value(result, M.DiskTotal, id));
            var free = Convert.ToDouble(disk["FreeSpace"]);
            Assert.InRange(Value(result, M.DiskFree, id), free - 5e8, free + 5e8);
            checkedVolumes++;
        }
        Assert.True(checkedVolumes > 0);
        Assert.All(result.Inventory.Disks!.Where(d => d.Kind == "physical" && d.HealthStatus is null), d => Assert.NotEmpty(d.HealthDiagnostic));
    }

    [Fact]
    public async Task Network_interfaces_are_reported_once_each_with_rates_on_the_second_run()
    {
        var source = new WindowsNetworkSource();
        var collector = new NetworkCollector(source, TimeProvider.System);
        await collector.CollectAsync(Context(), default);
        await Task.Delay(1100);
        var result = await collector.CollectAsync(Context(), default);
        Assert.Contains(result.Samples, s => s.Metric == M.NetRxBps);
        Assert.DoesNotContain(source.Read(), r => r.Name.EndsWith("-0000"));
    }

    [Fact]
    public async Task Service_states_match_the_service_control_manager()
    {
        var collector = new WindowsServiceCollector(new WmiServiceSource(), TimeProvider.System);
        var result = await collector.CollectAsync(Context("EventLog", "service-that-does-not-exist"), default);
        using var eventLog = new System.ServiceProcess.ServiceController("EventLog");
        var expected = eventLog.Status == System.ServiceProcess.ServiceControllerStatus.Running ? 1 : 0;
        Assert.Equal(expected, Value(result, M.ServiceUp, "EventLog"));
        Assert.Equal(0, Value(result, M.ServiceUp, "service-that-does-not-exist"));
        Assert.InRange(result.Inventory.Services!.Count, System.ServiceProcess.ServiceController.GetServices().Length - 5, int.MaxValue);
    }

    [Fact]
    public async Task Event_log_collection_works_without_elevation()
    {
        var result = await new WindowsEventCollector(TimeProvider.System).CollectAsync(Context(), default);
        Assert.All(result.Inventory.Events ?? [], e => Assert.NotEmpty(e.SourceKey));
    }

    [Fact]
    public void The_agent_secret_round_trips_through_dpapi()
    {
        var protector = new DpapiProtector();
        var secret = "agent-secret-value"u8.ToArray();
        var sealedData = protector.Protect(secret);
        Assert.NotEqual(secret, sealedData);
        Assert.Equal(secret, protector.Unprotect(sealedData));
    }

    [Theory]
    [InlineData("Wi-Fi-WFP Native MAC Layer LightWeight Filter-0000", true)]
    [InlineData("Wi-Fi", false)]
    [InlineData("Wi-Fi 2", false)]
    [InlineData("Orphan-Filter-0000", false)]
    public void Filter_driver_layers_are_recognised(string name, bool isFilter) =>
        Assert.Equal(isFilter, WindowsNetworkSource.IsFilterLayer(name, ["Wi-Fi", "Wi-Fi 2", name]));

    [Theory]
    [InlineData("Running", 0u, ServiceState.Running)]
    [InlineData("Stopped", 0u, ServiceState.Stopped)]
    [InlineData("Stopped", 1077u, ServiceState.Stopped)]
    [InlineData("Stopped", 1067u, ServiceState.Failed)]
    [InlineData("Start Pending", 0u, ServiceState.Other)]
    public void Service_states_are_mapped(string state, uint exitCode, ServiceState expected) =>
        Assert.Equal(expected, WindowsServiceCollector.ToState(new RawWindowsService("s", "s", state, "Auto", exitCode)));
}

public class IisAdapterTests
{
    private sealed class FakeIis : IIisEnvironment
    {
        public string? Status = "Running";
        public Func<IisConfiguration> Configuration = () => new IisConfiguration(
            [new IisSiteDto("Default Web Site", 1, "Started", [new IisBindingDto("http", "*:80:")], "DefaultAppPool"),
             new IisSiteDto("Intranet", 2, "Stopped", [], "Intranet")],
            [new IisAppPoolDto("DefaultAppPool", "Started", "ApplicationPoolIdentity", null, "v4.0", "Integrated", [new IisWorkerDto(100, null, null)]),
             new IisAppPoolDto("Intranet", "Stopped", "SpecificUser", @"CORP\svc-web", "", "Integrated", [])]);
        public Func<IisCounters> Counters = () => new IisCounters(
            new() { ["DefaultAppPool"] = 3, ["Intranet"] = 5 }, new() { ["Default Web Site"] = (4, 12.5) }, [(100, "DefaultAppPool")]);
        public string? ServerStatus() => Status;
        public IisConfiguration ReadConfiguration() => Configuration();
        public IisCounters ReadCounters() => Counters();
        public (long?, TimeSpan?) ReadProcess(int pid) => (2048, TimeSpan.FromSeconds(1));
    }

    private static Task<CollectionResult> Run(FakeIis iis, AgentOptions? options = null) =>
        new IisCollector(iis, Options.Create(options ?? new AgentOptions()), TimeProvider.System)
            .CollectAsync(new CollectionContext(new AgentPolicy(30, null, [])), default);

    private static double? Sample(CollectionResult r, string metric, string name) =>
        r.Samples.SingleOrDefault(s => s.Metric == metric && s.Dimensions!.ContainsValue(name))?.Value;

    [Fact]
    public async Task Reports_site_and_pool_state_bindings_identity_and_worker_memory()
    {
        var result = await Run(new FakeIis());
        Assert.Equal(1, Sample(result, M.IisSiteUp, "Default Web Site"));
        Assert.Equal(0, Sample(result, M.IisSiteUp, "Intranet"));
        Assert.Equal(0, Sample(result, M.IisPoolUp, "Intranet"));
        Assert.Equal(2048, Sample(result, M.IisPoolMemory, "DefaultAppPool"));
        Assert.Equal(4, Sample(result, M.IisConnections, "Default Web Site"));
        Assert.Equal(@"CORP\svc-web", result.Inventory.Iis!.ApplicationPools.Single(p => p.Name == "Intranet").IdentityUser);
    }

    [Fact]
    public async Task A_server_without_iis_is_unsupported()
    {
        var result = await Run(new FakeIis { Status = null });
        Assert.Equal(CollectorState.Unsupported, result.State);
        Assert.False(result.Inventory.Iis!.Installed);
        Assert.Empty(result.Samples);
    }

    [Fact]
    public async Task Without_configuration_access_pool_state_comes_from_counters_and_sites_are_not_invented()
    {
        var result = await Run(new FakeIis { Configuration = () => throw new UnauthorizedAccessException("redirection.config") });
        Assert.Equal(CollectorState.Partial, result.State);
        Assert.Contains("cannot be read", result.Message);
        Assert.Equal(1, Sample(result, M.IisPoolUp, "DefaultAppPool"));
        Assert.Equal(0, Sample(result, M.IisPoolUp, "Intranet"));
        Assert.DoesNotContain(result.Samples, s => s.Metric == M.IisSiteUp);
        Assert.Empty(result.Inventory.Iis!.Sites);
        Assert.Contains(result.Unavailable, u => u.Metric == M.IisSiteUp && u.State == CollectorState.PermissionDenied);
        Assert.All(result.Inventory.Iis.ApplicationPools, p => Assert.Null(p.IdentityType));
    }

    [Fact]
    public async Task Unreadable_pool_state_falls_back_to_the_was_counter()
    {
        var iis = new FakeIis();
        iis.Configuration = () => new IisConfiguration(
            [new IisSiteDto("Default Web Site", 1, "Unknown", [], "DefaultAppPool")],
            [new IisAppPoolDto("DefaultAppPool", "Unknown", "ApplicationPoolIdentity", null, "v4.0", "Integrated", [])]);
        var result = await Run(iis);
        Assert.Equal(1, Sample(result, M.IisPoolUp, "DefaultAppPool"));
        Assert.Null(Sample(result, M.IisSiteUp, "Default Web Site"));
        Assert.Contains(result.Unavailable, u => u.Metric == M.IisSiteUp && u.Target == "Default Web Site");
    }

    [Fact]
    public async Task Losing_both_sources_is_a_reported_failure()
    {
        var result = await Run(new FakeIis
        {
            Configuration = () => throw new UnauthorizedAccessException(),
            Counters = () => throw new InvalidOperationException("counters broken"),
        });
        Assert.Equal(CollectorState.PermissionDenied, result.State);
        Assert.Empty(result.Samples);
    }

    [Fact]
    public async Task The_real_environment_on_this_machine_never_throws()
    {
        using var environment = new WindowsIisEnvironment();
        var result = await new IisCollector(environment, Options.Create(new AgentOptions()), TimeProvider.System)
            .CollectAsync(new CollectionContext(new AgentPolicy(30, null, [])), default);
        if (result.State != CollectorState.Ok) Assert.NotEmpty(result.Message!);
    }
}

public class HyperVAdapterTests
{
    private sealed class Source(Func<List<HyperVVm>> read) : IHyperVSource
    {
        public List<HyperVVm> ReadVirtualMachines() => read();
    }

    private static Task<CollectionResult> Run(Func<List<HyperVVm>> read) =>
        new HyperVCollector(new Source(read), Options.Create(new AgentOptions()), TimeProvider.System)
            .CollectAsync(new CollectionContext(new AgentPolicy(30, null, [])), default);

    [Fact]
    public void Assigned_memory_is_not_presented_as_guest_consumption()
    {
        var vm = HyperVCollector.Map(new HyperVVm("id", "db01", 2, 4, 37, 8192, 60000));
        Assert.Equal(8192L * 1024 * 1024, vm.AllocatedMemoryBytes);
        Assert.Null(vm.GuestMemoryUsedBytes);
        Assert.Equal(37, vm.CpuUsagePercent);
        Assert.Equal(60, vm.UptimeSeconds);
        Assert.Contains(vm.Unavailable, u => u.Metric == M.VmMemUsed);
    }

    [Fact]
    public void A_stopped_vm_has_no_usage_figures()
    {
        var vm = HyperVCollector.Map(new HyperVVm("id", "old", 3, 2, 0, 0, 0));
        Assert.Equal("Off", vm.PowerState);
        Assert.Null(vm.CpuUsagePercent);
        Assert.Null(vm.UptimeSeconds);
    }

    [Fact]
    public async Task Access_denial_explains_the_required_group()
    {
        var result = await Run(() => throw new UnauthorizedAccessException("denied"));
        Assert.Equal(CollectorState.PermissionDenied, result.State);
        Assert.Contains("Hyper-V Administrators", result.Message);
    }

    [Fact]
    public async Task The_real_source_reports_a_state_on_this_machine()
    {
        var result = await new HyperVCollector(new WmiHyperVSource(), Options.Create(new AgentOptions()), TimeProvider.System)
            .CollectAsync(new CollectionContext(new AgentPolicy(30, null, [])), default);
        if (result.State is not (CollectorState.Ok or CollectorState.Partial)) Assert.NotEmpty(result.Message!);
    }
}
