using System.ComponentModel;
using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using NexusWatch.Agent.Core;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Windows;

internal static partial class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PerformanceInformation
    {
        public uint Size;
        public nuint CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
        public uint HandleCount, ProcessCount, ThreadCount;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    [LibraryImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetPerformanceInfo(ref PerformanceInformation information, uint size);
}

internal static class Wmi
{
    public static List<Dictionary<string, object?>> Query(string query, string scope = @"root\cimv2")
    {
        using var searcher = new ManagementObjectSearcher(scope, query);
        searcher.Options.Timeout = TimeSpan.FromSeconds(15);
        using var results = searcher.Get();
        var rows = new List<Dictionary<string, object?>>();
        foreach (var item in results)
        {
            using (item)
                rows.Add(item.Properties.Cast<PropertyData>().ToDictionary(p => p.Name, p => (object?)p.Value, StringComparer.OrdinalIgnoreCase));
        }
        return rows;
    }
}

public sealed class WindowsSystemCollector(TimeProvider clock) : ISystemMetricsCollector, IDisposable
{
    private PerformanceCounter? _cpu;
    private PerformanceCounter? _frequency;
    public string Name => "system";

    public async Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken ct)
    {
        var result = new CollectionResult();
        double? cpu = null;
        string? cpuError = null;
        try
        {
            if (_cpu is null)
            {
                _cpu = new PerformanceCounter("Processor Information", "% Processor Time", "_Total", readOnly: true);
                _cpu.NextValue();
                await Task.Delay(1000, ct); // rate counters need two samples
            }
            cpu = _cpu.NextValue();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        {
            cpuError = ex.Message;
            _cpu?.Dispose();
            _cpu = null;
        }

        var at = clock.GetUtcNow();
        if (cpu is { } c) result.Add(M.CpuUsage, Math.Clamp(c, 0, 100), at);
        else result.Missing(M.CpuUsage, CollectorState.Error, $"Processor performance counter failed: {cpuError}");

        result.Add(M.CpuCores, Environment.ProcessorCount, at);
        try
        {
            _frequency ??= new PerformanceCounter("Processor Information", "Processor Frequency", "0,0", readOnly: true);
            var mhz = _frequency.NextValue();
            if (mhz > 0) result.Add(M.CpuFrequency, mhz, at);
            else result.Missing(M.CpuFrequency, CollectorState.Unsupported, "Windows reports no processor frequency.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        {
            result.Missing(M.CpuFrequency, CollectorState.Unsupported, ex.Message);
        }

        var memory = new Native.MemoryStatusEx { Length = (uint)Marshal.SizeOf<Native.MemoryStatusEx>() };
        long? totalMemory = null;
        if (Native.GlobalMemoryStatusEx(ref memory))
        {
            totalMemory = (long)memory.TotalPhys;
            result.Add(M.MemTotal, memory.TotalPhys, at);
            result.Add(M.MemAvailable, memory.AvailPhys, at);
            result.Add(M.MemUsed, memory.TotalPhys - memory.AvailPhys, at);
            result.Add(M.MemUsage, (memory.TotalPhys - memory.AvailPhys) * 100.0 / memory.TotalPhys, at);
        }
        else result.Missing(M.MemUsage, CollectorState.Error, new Win32Exception().Message);

        try
        {
            // Page file figures (MB). A machine without a page file legitimately reports zero.
            var files = Wmi.Query("SELECT AllocatedBaseSize, CurrentUsage FROM Win32_PageFileUsage");
            result.Add(M.SwapTotal, files.Sum(f => Convert.ToDouble(f["AllocatedBaseSize"])) * 1024 * 1024, at);
            result.Add(M.SwapUsed, files.Sum(f => Convert.ToDouble(f["CurrentUsage"])) * 1024 * 1024, at);
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            result.Missing(M.SwapUsed, CollectorState.Error, $"Page file query failed: {ex.Message}");
        }

        var performance = new Native.PerformanceInformation { Size = (uint)Marshal.SizeOf<Native.PerformanceInformation>() };
        if (Native.GetPerformanceInfo(ref performance, performance.Size))
        {
            result.Add(M.ProcessCount, performance.ProcessCount, at);
            result.Add(M.ThreadCount, performance.ThreadCount, at);
        }
        else result.Missing(M.ThreadCount, CollectorState.Error, new Win32Exception().Message);

        result.Add(M.Uptime, Environment.TickCount64 / 1000.0, at);

        using var processor = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        result.Inventory = new InventoryDto
        {
            System = new SystemInfoDto(Environment.MachineName, RuntimeInformation.OSDescription, Environment.OSVersion.Version.ToString(),
                RuntimeInformation.OSArchitecture.ToString(), Environment.ProcessorCount,
                processor?.GetValue("~MHz") is int nominal ? nominal : null,
                (processor?.GetValue("ProcessorNameString") as string)?.Trim(), totalMemory, AgentInfo.IpAddresses()),
        };
        return result;
    }

    public void Dispose()
    {
        _cpu?.Dispose();
        _frequency?.Dispose();
    }
}

public sealed class WindowsDiskCollector(TimeProvider clock) : ISystemMetricsCollector, IDisposable
{
    private static readonly (string Metric, string Counter, double Scale, string? Basis)[] Counters =
    [
        (M.DiskReadBps, "Disk Read Bytes/sec", 1, null),
        (M.DiskWriteBps, "Disk Write Bytes/sec", 1, null),
        (M.DiskReadIops, "Disk Reads/sec", 1, null),
        (M.DiskWriteIops, "Disk Writes/sec", 1, null),
        (M.DiskReadLatency, "Avg. Disk sec/Read", 1000, M.DiskReadIops),
        (M.DiskWriteLatency, "Avg. Disk sec/Write", 1000, M.DiskWriteIops),
    ];

    private readonly Dictionary<(string Disk, string Counter), PerformanceCounter> _counters = [];
    public string Name => "disk";

    public async Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken ct)
    {
        var result = new CollectionResult();
        var disks = new List<DiskDto>();
        var volumes = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed).ToList();

        // Create missing counters first and prime them together, so they share one sampling delay.
        var failures = new Dictionary<string, string>();
        var primed = false;
        foreach (var volume in volumes)
        {
            var instance = volume.Name.TrimEnd('\\');
            foreach (var counter in Counters)
            {
                if (_counters.ContainsKey((instance, counter.Counter))) continue;
                try
                {
                    var created = new PerformanceCounter("LogicalDisk", counter.Counter, instance, readOnly: true);
                    created.NextValue();
                    _counters[(instance, counter.Counter)] = created;
                    primed = true;
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or UnauthorizedAccessException)
                {
                    failures[instance] = ex.Message;
                }
            }
        }
        if (primed) await Task.Delay(1000, ct);

        var at = clock.GetUtcNow();
        foreach (var volume in volumes)
        {
            var instance = volume.Name.TrimEnd('\\');
            var dim = ("disk", instance);
            if (!volume.IsReady)
            {
                result.Missing(M.DiskUsage, CollectorState.Error, "The volume is not ready (locked or offline).", instance);
                continue;
            }
            try
            {
                var total = volume.TotalSize;
                var free = volume.TotalFreeSpace;
                result.Add(M.DiskTotal, total, at, dim);
                result.Add(M.DiskFree, free, at, dim);
                result.Add(M.DiskUsed, total - free, at, dim);
                if (total > 0) result.Add(M.DiskUsage, (total - free) * 100.0 / total, at, dim);
                disks.Add(new DiskDto(instance, "logical", volume.DriveFormat, volume.VolumeLabel, total, free, null,
                    "Health applies to physical disks, not volumes."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Missing(M.DiskUsage, CollectorState.PermissionDenied, ex.Message, instance);
            }

            var values = new Dictionary<string, double>();
            foreach (var counter in Counters)
            {
                if (!_counters.TryGetValue((instance, counter.Counter), out var c))
                {
                    result.Missing(counter.Metric, CollectorState.Error, failures.GetValueOrDefault(instance, "Counter unavailable."), instance);
                    continue;
                }
                try
                {
                    var value = c.NextValue() * counter.Scale;
                    values[counter.Metric] = value;
                    // With no operations in the interval there is no latency to report; zero would be invented.
                    if (counter.Basis is null || values.GetValueOrDefault(counter.Basis) > 0) result.Add(counter.Metric, value, at, dim);
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    result.Missing(counter.Metric, CollectorState.Error, ex.Message, instance);
                    c.Dispose();
                    _counters.Remove((instance, counter.Counter));
                }
            }
        }

        disks.AddRange(PhysicalDisks(result));
        result.Inventory = new InventoryDto { Disks = disks };
        return result;
    }

    private static List<DiskDto> PhysicalDisks(CollectionResult result)
    {
        try
        {
            return Wmi.Query("SELECT FriendlyName, Size, MediaType, HealthStatus, DeviceId FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage")
                .Select(d =>
                {
                    string? health = Convert.ToInt32(d["HealthStatus"] ?? 5) switch { 0 => "Healthy", 1 => "Warning", 2 => "Unhealthy", _ => null };
                    var media = Convert.ToInt32(d["MediaType"] ?? 0) switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => null };
                    return new DiskDto($"PhysicalDisk{d["DeviceId"]}", "physical", null, null, Convert.ToInt64(d["Size"] ?? 0L), null, health,
                        health is null ? "Windows Storage reports the health state as unknown."
                            : "Health state as reported by the Windows Storage subsystem (not raw SMART attributes).",
                        d["FriendlyName"] as string, media);
                }).ToList();
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            var reason = $"Disk health is unavailable to this account: {ex.Message.Trim()}";
            result.Missing("disk.health", CollectorState.PermissionDenied, reason);
            try
            {
                return Wmi.Query("SELECT Index, Model, Size FROM Win32_DiskDrive")
                    .Select(d => new DiskDto($"PhysicalDisk{d["Index"]}", "physical", null, null,
                        d["Size"] is null ? null : Convert.ToInt64(d["Size"]), null, null, reason, d["Model"] as string))
                    .ToList();
            }
            catch (Exception inner) when (inner is ManagementException or COMException or UnauthorizedAccessException)
            {
                result.Missing("disk.physical_inventory", CollectorState.PermissionDenied, inner.Message);
                return [];
            }
        }
    }

    public void Dispose()
    {
        foreach (var counter in _counters.Values) counter.Dispose();
    }
}

public sealed class WindowsNetworkSource : INetworkCounterSource
{
    /// <summary>
    /// Windows lists each NDIS filter driver bound to an adapter as another interface named
    /// "{adapter}-{filter}-0000" that repeats the adapter's counters. Counting them would multiply traffic.
    /// </summary>
    public static bool IsFilterLayer(string name, IReadOnlyCollection<string> allNames) =>
        name.Length > 5 && name[^5] == '-' && name.AsSpan(name.Length - 4).IndexOfAnyExceptInRange('0', '9') < 0
        && allNames.Any(other => other.Length < name.Length && name.StartsWith(other + "-", StringComparison.Ordinal));

    public IReadOnlyList<InterfaceReading> Read()
    {
        var readings = new List<InterfaceReading>();
        var candidates = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .GroupBy(n => n.Name).Select(g => g.First()).ToList();
        var names = candidates.Select(n => n.Name).ToList();
        foreach (var nic in candidates.Where(n => !IsFilterLayer(n.Name, names)))
        {
            IPInterfaceStatistics? s = null;
            try { s = nic.GetIPStatistics(); }
            catch (NetworkInformationException) { }
            var physical = nic.GetPhysicalAddress().GetAddressBytes();
            readings.Add(new InterfaceReading(nic.Name, nic.Description, nic.OperationalStatus == OperationalStatus.Up,
                nic.Speed > 0 ? nic.Speed : null, physical.Length > 0 ? Convert.ToHexString(physical) : null,
                nic.GetIPProperties().UnicastAddresses.Select(a => a.Address.ToString()).ToList(),
                s?.BytesReceived, s?.BytesSent,
                s is null ? null : s.UnicastPacketsReceived + s.NonUnicastPacketsReceived,
                s is null ? null : s.UnicastPacketsSent + s.NonUnicastPacketsSent,
                s?.IncomingPacketsWithErrors, s?.OutgoingPacketsWithErrors, s?.IncomingPacketsDiscarded, s?.OutgoingPacketsDiscarded));
        }
        return readings;
    }
}
