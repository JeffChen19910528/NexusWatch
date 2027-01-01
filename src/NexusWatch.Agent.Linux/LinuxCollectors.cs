using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using NexusWatch.Agent.Core;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Linux;

public sealed record LinuxPaths(string Proc = "/proc", string Sys = "/sys", string Etc = "/etc");

internal static class Files
{
    public static string? TryRead(string path)
    {
        try { return File.ReadAllText(path).Trim(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static long? TryReadLong(string path) =>
        long.TryParse(TryRead(path), CultureInfo.InvariantCulture, out var v) ? v : null;
}

public sealed class LinuxSystemCollector(LinuxPaths paths, TimeProvider clock) : ISystemMetricsCollector
{
    private LinuxParsers.CpuTimes? _previous;
    public string Name => "system";

    public async Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken ct)
    {
        var result = new CollectionResult();
        var current = LinuxParsers.ParseCpuTimes(await File.ReadAllTextAsync($"{paths.Proc}/stat", ct));
        if (_previous is null)
        {
            _previous = current;
            await Task.Delay(500, ct); // a utilisation figure needs two readings
            current = LinuxParsers.ParseCpuTimes(await File.ReadAllTextAsync($"{paths.Proc}/stat", ct));
        }
        var at = clock.GetUtcNow();
        if (LinuxParsers.CpuPercent(_previous.Value, current) is { } cpu) result.Add(M.CpuUsage, cpu, at);
        _previous = current;

        var cores = Environment.ProcessorCount;
        result.Add(M.CpuCores, cores, at);

        var cpuInfo = Files.TryRead($"{paths.Proc}/cpuinfo") ?? "";
        var frequencies = cpuInfo.Split('\n').Where(l => l.StartsWith("cpu MHz", StringComparison.Ordinal))
            .Select(l => double.TryParse(l.Split(':')[1].Trim(), CultureInfo.InvariantCulture, out var f) ? f : (double?)null)
            .OfType<double>().ToList();
        double? frequency = Files.TryReadLong($"{paths.Sys}/devices/system/cpu/cpu0/cpufreq/scaling_cur_freq") is { } khz
            ? khz / 1000.0 : frequencies.Count > 0 ? frequencies.Average() : null;
        if (frequency is { } mhz) result.Add(M.CpuFrequency, mhz, at);
        else result.Missing(M.CpuFrequency, CollectorState.Unsupported, "The kernel exposes no CPU frequency on this machine.");

        var memory = LinuxParsers.ParseMemInfo(await File.ReadAllTextAsync($"{paths.Proc}/meminfo", ct));
        var total = memory["MemTotal"];
        result.Add(M.MemTotal, total, at);
        if (memory.TryGetValue("MemAvailable", out var available))
        {
            result.Add(M.MemAvailable, available, at);
            result.Add(M.MemUsed, total - available, at);
            result.Add(M.MemUsage, (total - available) * 100.0 / total, at);
        }
        else result.Missing(M.MemAvailable, CollectorState.Unsupported, "Kernel does not report MemAvailable (3.14 or newer required).");

        result.Add(M.SwapTotal, memory.GetValueOrDefault("SwapTotal"), at);
        result.Add(M.SwapUsed, memory.GetValueOrDefault("SwapTotal") - memory.GetValueOrDefault("SwapFree"), at);

        var uptime = (await File.ReadAllTextAsync($"{paths.Proc}/uptime", ct)).Split(' ')[0];
        result.Add(M.Uptime, double.Parse(uptime, CultureInfo.InvariantCulture), at);
        result.Add(M.ProcessCount, Directory.EnumerateDirectories(paths.Proc).Count(d => Path.GetFileName(d).All(char.IsAsciiDigit)), at);
        // The fourth field of loadavg is "runnable/total scheduling entities", i.e. threads.
        var load = (await File.ReadAllTextAsync($"{paths.Proc}/loadavg", ct)).Split(' ');
        if (load.Length > 3 && int.TryParse(load[3].Split('/')[^1], out var threads)) result.Add(M.ThreadCount, threads, at);

        var release = LinuxParsers.ParseOsRelease(Files.TryRead($"{paths.Etc}/os-release") ?? "");
        var model = cpuInfo.Split('\n').FirstOrDefault(l => l.StartsWith("model name", StringComparison.Ordinal))?.Split(':', 2)[1].Trim();
        result.Inventory = new InventoryDto
        {
            System = new SystemInfoDto(Environment.MachineName, release.GetValueOrDefault("PRETTY_NAME", "Linux"),
                Files.TryRead($"{paths.Proc}/sys/kernel/osrelease") ?? Environment.OSVersion.VersionString,
                RuntimeInformation.OSArchitecture.ToString(), cores, null, model, total, AgentInfo.IpAddresses()),
        };
        return result;
    }
}

public sealed class LinuxDiskCollector(LinuxPaths paths, TimeProvider clock) : ISystemMetricsCollector
{
    private readonly RateTracker _rates = new();
    private Dictionary<string, LinuxParsers.DiskStats> _previous = [];
    public string Name => "disk";

    private const string HealthDiagnostic =
        "SMART health is not collected: it needs privileged raw device access, which this agent deliberately does not have.";

    public async Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken ct)
    {
        var at = clock.GetUtcNow();
        var result = new CollectionResult();
        var disks = new List<DiskDto>();
        var mounts = LinuxParsers.ParseMounts(await File.ReadAllTextAsync($"{paths.Proc}/mounts", ct));
        var stats = LinuxParsers.ParseDiskStats(await File.ReadAllTextAsync($"{paths.Proc}/diskstats", ct));

        foreach (var mount in mounts)
        {
            var dim = ("disk", mount.MountPoint);
            try
            {
                var drive = new DriveInfo(mount.MountPoint);
                var total = drive.TotalSize;
                if (total <= 0) continue;
                var free = drive.AvailableFreeSpace;
                // Matches df: reserved blocks count as neither used nor available.
                var used = total - drive.TotalFreeSpace;
                result.Add(M.DiskTotal, total, at, dim);
                result.Add(M.DiskUsed, used, at, dim);
                result.Add(M.DiskFree, free, at, dim);
                if (used + free > 0) result.Add(M.DiskUsage, used * 100.0 / (used + free), at, dim);
                disks.Add(new DiskDto(mount.MountPoint, "logical", mount.FileSystem, mount.Device, total, free, null, HealthDiagnostic));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Missing(M.DiskUsage, ex is UnauthorizedAccessException ? CollectorState.PermissionDenied : CollectorState.Error,
                    ex.Message, mount.MountPoint);
            }

            var device = ResolveDevice(mount.Device);
            if (device is null || !stats.TryGetValue(device, out var s))
            {
                result.Missing(M.DiskReadBps, CollectorState.Unsupported, "No kernel block device statistics for this mount.", mount.MountPoint);
                continue;
            }
            void Rate(string metric, long counter, double scale = 1)
            {
                if (_rates.Rate($"{mount.MountPoint}/{metric}", counter, at) is { } r) result.Add(metric, r * scale, at, dim);
            }
            Rate(M.DiskReadBps, s.SectorsRead, 512);
            Rate(M.DiskWriteBps, s.SectorsWritten, 512);
            Rate(M.DiskReadIops, s.Reads);
            Rate(M.DiskWriteIops, s.Writes);
            if (_previous.TryGetValue(device, out var before))
            {
                // Latency is defined only when operations completed in the interval.
                if (s.Reads > before.Reads) result.Add(M.DiskReadLatency, (double)(s.ReadMs - before.ReadMs) / (s.Reads - before.Reads), at, dim);
                if (s.Writes > before.Writes) result.Add(M.DiskWriteLatency, (double)(s.WriteMs - before.WriteMs) / (s.Writes - before.Writes), at, dim);
            }
        }
        _previous = stats;
        disks.AddRange(PhysicalDisks());
        result.Inventory = new InventoryDto { Disks = disks };
        if (mounts.Count == 0) return CollectionResult.Failed(CollectorState.Error, "No supported file systems are mounted.");
        return result;
    }

    private static string? ResolveDevice(string device)
    {
        if (!device.StartsWith("/dev/", StringComparison.Ordinal)) return null;
        try { return Path.GetFileName(new FileInfo(device).ResolveLinkTarget(true)?.FullName ?? device); }
        catch (IOException) { return Path.GetFileName(device); }
    }

    private IEnumerable<DiskDto> PhysicalDisks()
    {
        var root = $"{paths.Sys}/block";
        if (!Directory.Exists(root)) yield break;
        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(directory);
            if (name.StartsWith("loop", StringComparison.Ordinal) || name.StartsWith("ram", StringComparison.Ordinal)
                || name.StartsWith("zram", StringComparison.Ordinal) || name.StartsWith("dm-", StringComparison.Ordinal)) continue;
            var sectors = Files.TryReadLong($"{directory}/size");
            if (sectors is null or 0) continue;
            var rotational = Files.TryRead($"{directory}/queue/rotational");
            yield return new DiskDto(name, "physical", null, null, sectors * 512, null, null, HealthDiagnostic,
                Files.TryRead($"{directory}/device/model"), rotational == "1" ? "Rotational" : rotational == "0" ? "Non-rotational" : null);
        }
    }
}

public sealed class LinuxNetworkSource(LinuxPaths paths) : INetworkCounterSource
{
    public IReadOnlyList<InterfaceReading> Read()
    {
        var addresses = NetworkInterface.GetAllNetworkInterfaces().ToDictionary(
            n => n.Name, n => n.GetIPProperties().UnicastAddresses.Select(a => a.Address.ToString()).ToList());
        return Directory.EnumerateDirectories($"{paths.Sys}/class/net")
            .Select(directory =>
            {
                var name = Path.GetFileName(directory);
                long? Counter(string counter) => Files.TryReadLong($"{directory}/statistics/{counter}");
                var speed = Files.TryReadLong($"{directory}/speed"); // virtual links report -1 or fail
                var state = Files.TryRead($"{directory}/operstate");
                return new InterfaceReading(name, null, state is "up" or "unknown", speed > 0 ? speed * 1_000_000 : null,
                    Files.TryRead($"{directory}/address"), addresses.GetValueOrDefault(name, []),
                    Counter("rx_bytes"), Counter("tx_bytes"), Counter("rx_packets"), Counter("tx_packets"),
                    Counter("rx_errors"), Counter("tx_errors"), Counter("rx_dropped"), Counter("tx_dropped"));
            })
            // Container veth pairs and the loopback device are noise, not host connectivity.
            .Where(r => r.Name != "lo" && !r.Name.StartsWith("veth", StringComparison.Ordinal))
            .OrderBy(r => r.Name, StringComparer.Ordinal).ToList();
    }
}

public interface ICommandRunner
{
    Task<(int ExitCode, string Output, string Error)> RunAsync(string file, string[] arguments, CancellationToken ct);
}

/// <summary>Runs fixed, read-only system queries. Arguments are passed as a list, never through a shell.</summary>
public sealed class CommandRunner : ICommandRunner
{
    public async Task<(int, string, string)> RunAsync(string file, string[] arguments, CancellationToken ct)
    {
        var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        start.Environment["LC_ALL"] = "C";
        // Child tools must not talk to the agent's own systemd notification socket.
        start.Environment.Remove("NOTIFY_SOCKET");
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {file}.");
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(ct);
            var error = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            return (process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }
}

public sealed class SystemdServiceCollector(ICommandRunner commands, TimeProvider clock) : IServiceMetricsCollector
{
    public string Name => "services";
    public TimeSpan? MinimumInterval => TimeSpan.FromSeconds(25);

    public async Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken ct)
    {
        int exit;
        string output, error;
        try
        {
            (exit, output, error) = await commands.RunAsync("systemctl",
                ["list-units", "--type=service", "--all", "--no-legend", "--plain", "--no-pager"], ct);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return CollectionResult.Failed(CollectorState.Unsupported, "systemctl is not available: this host does not use systemd.");
        }
        if (exit != 0) return CollectionResult.Failed(CollectorState.Error, $"systemctl failed: {error.Trim()}");

        var units = LinuxParsers.ParseUnits(output);
        var (filesExit, files, _) = await commands.RunAsync("systemctl",
            ["list-unit-files", "--type=service", "--no-legend", "--plain", "--no-pager"], ct);
        var startModes = filesExit == 0 ? LinuxParsers.ParseUnitFiles(files) : [];

        var at = clock.GetUtcNow();
        var services = units.Where(u => u.Load != "not-found")
            .Select(u => new ServiceDto(u.Name, u.Description, LinuxParsers.ToState(u), startModes.GetValueOrDefault(u.Name), $"{u.Active} ({u.Sub})"))
            .ToList();

        var result = new CollectionResult();
        var byName = services.ToLookup(s => s.Name, StringComparer.Ordinal);
        foreach (var watched in context.Policy.WatchedServices)
        {
            var name = watched.EndsWith(".service", StringComparison.Ordinal) ? watched : watched + ".service";
            var match = byName[name].FirstOrDefault();
            // A watched unit that systemd no longer lists is not running.
            result.Add(M.ServiceUp, match?.State == ServiceState.Running ? 1 : 0, at, ("service", watched));
        }
        result.Inventory = new InventoryDto { Services = services };
        return result;
    }
}

public sealed class JournalEventCollector(ICommandRunner commands, TimeProvider clock) : ISystemMetricsCollector
{
    private DateTimeOffset? _since;
    public string Name => "events";
    public TimeSpan? MinimumInterval => TimeSpan.FromSeconds(55);

    public async Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var since = _since ?? now.AddHours(-1);
        int exit;
        string output, error;
        try
        {
            (exit, output, error) = await commands.RunAsync("journalctl",
                ["--priority=err", $"--since=@{since.ToUnixTimeSeconds()}", "--output=json", "--no-pager", "--lines=200"], ct);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return CollectionResult.Failed(CollectorState.Unsupported, "journalctl is not available on this host.");
        }
        if (exit != 0) return CollectionResult.Failed(CollectorState.Error, $"journalctl failed: {error.Trim()}");

        var events = ParseJournal(output);
        _since = now;
        var result = new CollectionResult { Inventory = new InventoryDto { Events = events.Count > 0 ? events : null } };
        if (error.Contains("not seeing messages from other users", StringComparison.OrdinalIgnoreCase)
            || error.Contains("insufficient permissions", StringComparison.OrdinalIgnoreCase))
            result.Missing("system.events", CollectorState.PermissionDenied,
                "Only part of the journal is readable. Add the agent account to the systemd-journal group.");
        return result;
    }

    public static List<DeviceEventDto> ParseJournal(string output)
    {
        var events = new List<DeviceEventDto>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!line.StartsWith('{')) continue;
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            string? Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (Text("MESSAGE") is not { } message || Text("__CURSOR") is not { } cursor
                || !long.TryParse(Text("__REALTIME_TIMESTAMP"), out var microseconds)) continue;
            var priority = Text("PRIORITY");
            events.Add(new DeviceEventDto(cursor, Text("SYSLOG_IDENTIFIER") ?? Text("_SYSTEMD_UNIT") ?? "journal",
                priority is "0" or "1" or "2" ? "Critical" : "Error", message,
                DateTimeOffset.UnixEpoch.AddTicks(microseconds * 10)));
        }
        return events;
    }
}
