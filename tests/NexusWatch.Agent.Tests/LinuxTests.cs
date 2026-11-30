using Microsoft.Extensions.Options;
using NexusWatch.Agent.Core;
using NexusWatch.Agent.Linux;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Tests;

/// <summary>Runs only on a real Linux kernel; reported as skipped elsewhere.</summary>
public sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute()
    {
        if (!OperatingSystem.IsLinux()) Skip = "Requires Linux (run this project under WSL or a Linux host).";
    }
}

public class LinuxParserTests
{
    [Fact]
    public void Cpu_utilisation_comes_from_the_difference_between_two_readings()
    {
        var a = LinuxParsers.ParseCpuTimes("cpu  100 0 100 700 100 0 0 0 0 0\ncpu0 1 2 3 4\n");
        var b = LinuxParsers.ParseCpuTimes("cpu  200 0 150 800 150 0 0 0 0 0\n");
        // busy +150, total +300
        Assert.Equal(50, LinuxParsers.CpuPercent(a, b));
        Assert.Null(LinuxParsers.CpuPercent(a, a));
    }

    [Fact]
    public void Meminfo_is_converted_to_bytes()
    {
        var m = LinuxParsers.ParseMemInfo("MemTotal:       16000 kB\nMemAvailable:    4000 kB\nHugePages_Total:       2\n");
        Assert.Equal(16000 * 1024, m["MemTotal"]);
        Assert.Equal(2, m["HugePages_Total"]);
    }

    [Fact]
    public void Only_real_filesystems_are_listed_once_per_device()
    {
        var mounts = LinuxParsers.ParseMounts(
            "/dev/sda1 / ext4 rw 0 0\nproc /proc proc rw 0 0\ntmpfs /run tmpfs rw 0 0\n/dev/sda1 /var/snap ext4 rw 0 0\n"
            + "/dev/sdb1 /mnt/my\\040data xfs rw 0 0\nsnapfuse /snap/x squashfs ro 0 0\n");
        Assert.Equal(["/", "/mnt/my data"], mounts.Select(m => m.MountPoint));
        Assert.Equal(["/"], LinuxParsers.ParseMounts("overlay / overlay rw 0 0\noverlay /var/lib/docker/x/merged overlay rw 0 0\n").Select(m => m.MountPoint));
    }

    [Fact]
    public void Disk_statistics_use_the_documented_columns()
    {
        var s = LinuxParsers.ParseDiskStats("   8       0 sda 100 5 2000 300 50 2 800 90 0 100 390\n")["sda"];
        Assert.Equal(new LinuxParsers.DiskStats(100, 2000, 300, 50, 800, 90), s);
    }

    private const string Units = """
        cron.service       loaded    active   running Regular background program processing daemon
        broken.service     loaded    failed   failed  A broken unit
        idle.service       loaded    inactive dead    Idle unit
        ghost.service      not-found inactive dead    ghost.service
        """;

    private sealed class FakeCommands(Func<string, string[], (int, string, string)> run) : ICommandRunner
    {
        public Task<(int ExitCode, string Output, string Error)> RunAsync(string file, string[] arguments, CancellationToken ct) =>
            Task.FromResult(run(file, arguments));
    }

    [Fact]
    public async Task Systemd_states_are_mapped_and_watched_services_report_availability()
    {
        var commands = new FakeCommands((_, a) => a[0] == "list-units" ? (0, Units, "") : (0, "cron.service enabled enabled\n", ""));
        var collector = new SystemdServiceCollector(commands, TimeProvider.System);
        var result = await collector.CollectAsync(new CollectionContext(new AgentPolicy(30, null, ["cron", "broken.service", "missing"])), default);

        var services = result.Inventory.Services!.ToDictionary(s => s.Name);
        Assert.Equal(ServiceState.Running, services["cron.service"].State);
        Assert.Equal(ServiceState.Failed, services["broken.service"].State);
        Assert.Equal(ServiceState.Stopped, services["idle.service"].State);
        Assert.DoesNotContain("ghost.service", services.Keys);
        Assert.Equal("enabled", services["cron.service"].StartMode);
        Assert.Equal([1d, 0d, 0d], result.Samples.Select(s => s.Value));
    }

    [Fact]
    public async Task A_host_without_systemd_is_reported_as_unsupported()
    {
        var collector = new SystemdServiceCollector(new FakeCommands((_, _) => throw new System.ComponentModel.Win32Exception()), TimeProvider.System);
        var result = await collector.CollectAsync(new CollectionContext(new AgentPolicy(30, null, [])), default);
        Assert.Equal(CollectorState.Unsupported, result.State);
        Assert.Contains("systemd", result.Message);
    }

    [Fact]
    public async Task Journal_permission_limits_are_surfaced()
    {
        var json = """{"__CURSOR":"c1","__REALTIME_TIMESTAMP":"1760000000000000","PRIORITY":"2","SYSLOG_IDENTIFIER":"kernel","MESSAGE":"disk failure"}""";
        var collector = new JournalEventCollector(new FakeCommands((_, _) =>
            (0, json + "\n", "Hint: You are currently not seeing messages from other users and the system.")), TimeProvider.System);
        var result = await collector.CollectAsync(new CollectionContext(new AgentPolicy(30, null, [])), default);
        var e = Assert.Single(result.Inventory.Events!);
        Assert.Equal(("c1", "Critical", "disk failure"), (e.SourceKey, e.Level, e.Message));
        Assert.Equal(CollectorState.PermissionDenied, Assert.Single(result.Unavailable).State);
    }
}

/// <summary>Real collectors on a real kernel, checked against independent sources.</summary>
public class LinuxRealCollectorTests
{
    private static CollectionContext Context => new(new AgentPolicy(30, null, []));
    private static double Value(CollectionResult r, string metric) => r.Samples.Single(s => s.Metric == metric).Value;

    [LinuxFact]
    public async Task System_metrics_match_proc_and_the_runtime()
    {
        var result = await new LinuxSystemCollector(new LinuxPaths(), TimeProvider.System).CollectAsync(Context, default);
        var meminfo = File.ReadAllLines("/proc/meminfo").First(l => l.StartsWith("MemTotal:"));
        var expectedTotal = long.Parse(meminfo.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]) * 1024;
        Assert.Equal(expectedTotal, Value(result, M.MemTotal));
        Assert.Equal(Environment.ProcessorCount, Value(result, M.CpuCores));
        Assert.InRange(Value(result, M.CpuUsage), 0, 100);
        Assert.Equal(Value(result, M.MemTotal), Value(result, M.MemUsed) + Value(result, M.MemAvailable));
        var uptime = double.Parse(File.ReadAllText("/proc/uptime").Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(Value(result, M.Uptime), uptime - 5, uptime + 1);
    }

    [LinuxFact]
    public async Task Root_disk_capacity_matches_df()
    {
        var result = await new LinuxDiskCollector(new LinuxPaths(), TimeProvider.System).CollectAsync(Context, default);
        var df = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("df", "-B1 --output=size,used /") { RedirectStandardOutput = true })!;
        var line = (await df.StandardOutput.ReadToEndAsync()).Split('\n')[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        double Disk(string metric) => result.Samples.Single(s => s.Metric == metric && s.Dimensions!["disk"] == "/").Value;
        Assert.Equal(double.Parse(line[0]), Disk(M.DiskTotal));
        Assert.InRange(Disk(M.DiskUsed), double.Parse(line[1]) - 64 * 1024 * 1024, double.Parse(line[1]) + 64 * 1024 * 1024);
    }

    [LinuxFact]
    public async Task Network_counters_are_read_and_rates_appear_on_the_second_run()
    {
        var collector = new NetworkCollector(new LinuxNetworkSource(new LinuxPaths()), TimeProvider.System);
        var first = await collector.CollectAsync(Context, default);
        Assert.DoesNotContain(first.Samples, s => s.Metric == M.NetRxBps);
        await Task.Delay(1100);
        var second = await collector.CollectAsync(Context, default);
        Assert.Contains(second.Samples, s => s.Metric == M.NetRxBps);
        Assert.DoesNotContain(second.Inventory.NetworkInterfaces!, n => n.Name == "lo");
    }

    [LinuxFact]
    public async Task Collection_works_without_root_and_processes_are_listed()
    {
        Assert.NotEqual("root", Environment.UserName);
        var collector = new ProcessCollector(Options.Create(new AgentOptions()), TimeProvider.System);
        var result = await collector.CollectAsync(Context, default);
        Assert.Contains(result.Inventory.Processes!, p => p.Pid == Environment.ProcessId);
    }
}
