using System.Text;

namespace NexusWatch.Contracts;

/// <summary>Canonical metric names. Units are fixed per metric (see <see cref="MetricCatalog"/>).</summary>
public static class M
{
    public const string CpuUsage = "cpu.usage_percent";
    public const string CpuCores = "cpu.logical_cores";
    public const string CpuFrequency = "cpu.frequency_mhz";
    public const string MemTotal = "memory.total_bytes";
    public const string MemUsed = "memory.used_bytes";
    public const string MemAvailable = "memory.available_bytes";
    public const string MemUsage = "memory.usage_percent";
    public const string SwapTotal = "memory.swap_total_bytes";
    public const string SwapUsed = "memory.swap_used_bytes";
    public const string Uptime = "system.uptime_seconds";
    public const string ProcessCount = "system.process_count";
    public const string ThreadCount = "system.thread_count";
    public const string DiskTotal = "disk.total_bytes";
    public const string DiskUsed = "disk.used_bytes";
    public const string DiskFree = "disk.free_bytes";
    public const string DiskUsage = "disk.usage_percent";
    public const string DiskReadBps = "disk.read_bytes_per_sec";
    public const string DiskWriteBps = "disk.write_bytes_per_sec";
    public const string DiskReadIops = "disk.read_iops";
    public const string DiskWriteIops = "disk.write_iops";
    public const string DiskReadLatency = "disk.read_latency_ms";
    public const string DiskWriteLatency = "disk.write_latency_ms";
    public const string NetUp = "network.interface_up";
    public const string NetRxBps = "network.receive_bytes_per_sec";
    public const string NetTxBps = "network.transmit_bytes_per_sec";
    public const string NetSpeed = "network.speed_bits_per_sec";
    public const string NetRxPackets = "network.receive_packets_per_sec";
    public const string NetTxPackets = "network.transmit_packets_per_sec";
    public const string NetRxErrors = "network.receive_errors_total";
    public const string NetTxErrors = "network.transmit_errors_total";
    public const string NetRxDrops = "network.receive_drops_total";
    public const string NetTxDrops = "network.transmit_drops_total";
    public const string ServiceUp = "service.up";
    public const string IisSiteUp = "iis.site.up";
    public const string IisPoolUp = "iis.apppool.up";
    public const string IisConnections = "iis.site.current_connections";
    public const string IisRequestsPerSec = "iis.site.requests_per_sec";
    public const string IisPoolMemory = "iis.apppool.working_set_bytes";
    public const string IisPoolCpu = "iis.apppool.cpu_percent";
    public const string IisPoolWorkers = "iis.apppool.worker_processes";
    public const string IisLogRequests = "iis.log.requests";
    public const string IisLog2xx = "iis.log.status_2xx";
    public const string IisLog3xx = "iis.log.status_3xx";
    public const string IisLog4xx = "iis.log.status_4xx";
    public const string IisLog5xx = "iis.log.status_5xx";
    public const string IisLogResponseAvg = "iis.log.response_time_avg_ms";
    public const string IisLogResponseP95 = "iis.log.response_time_p95_ms";
    public const string VmUp = "vm.powered_on";
    public const string VmCpuUsage = "vm.cpu_usage_percent";
    public const string VmCpuMhz = "vm.cpu_usage_mhz";
    public const string VmVcpu = "vm.allocated_vcpu";
    public const string VmMemAllocated = "vm.allocated_memory_bytes";
    public const string VmMemUsed = "vm.guest_memory_used_bytes";
    public const string VmMemUsage = "vm.guest_memory_usage_percent";
    public const string VmDiskCapacity = "vm.virtual_disk_capacity_bytes";
    public const string VmUptime = "vm.uptime_seconds";
    public const string VmNetBps = "vm.network_bytes_per_sec";
    public const string HypervisorUp = "hypervisor.up";
    public const string HostCpuUsage = "hypervisor.host_cpu_usage_percent";
    public const string HostMemUsage = "hypervisor.host_memory_usage_percent";
    public const string ProbeUp = "probe.up";
    public const string ProbeResponse = "probe.response_ms";
    public const string ProbePacketLoss = "probe.packet_loss_percent";
    public const string SnmpUp = "snmp.up";
    public const string SnmpUptime = "snmp.uptime_seconds";
    public const string SnmpIfUp = "snmp.interface_up";
    public const string SnmpIfRxBps = "snmp.interface_receive_bytes_per_sec";
    public const string SnmpIfTxBps = "snmp.interface_transmit_bytes_per_sec";
    public const string SnmpIfUtilization = "snmp.interface_utilization_percent";
    public const string SnmpIfRxErrors = "snmp.interface_receive_errors_total";
    public const string SnmpIfTxErrors = "snmp.interface_transmit_errors_total";
    public const string SnmpCpuUsage = "snmp.cpu_usage_percent";
    public const string DeviceUp = "device.up";
}

public static class MetricUnits
{
    public const string Percent = "percent";
    public const string Bytes = "bytes";
    public const string BytesPerSec = "bytes_per_second";
    public const string BitsPerSec = "bits_per_second";
    public const string PerSec = "per_second";
    public const string Count = "count";
    public const string Seconds = "seconds";
    public const string Milliseconds = "milliseconds";
    public const string Megahertz = "megahertz";
    public const string Boolean = "boolean";
}

public static class MetricCatalog
{
    public static readonly IReadOnlyDictionary<string, string> Units = Build();

    private static Dictionary<string, string> Build()
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in typeof(M).GetFields())
        {
            var name = (string)field.GetRawConstantValue()!;
            d[name] = UnitFor(name);
        }
        return d;
    }

    private static string UnitFor(string n)
    {
        if (n.EndsWith("_percent")) return MetricUnits.Percent;
        if (n.EndsWith("bytes_per_sec")) return MetricUnits.BytesPerSec;
        if (n.EndsWith("bits_per_sec")) return MetricUnits.BitsPerSec;
        if (n.EndsWith("packets_per_sec") || n.EndsWith("requests_per_sec") || n.EndsWith("_iops")) return MetricUnits.PerSec;
        if (n.EndsWith("_bytes")) return MetricUnits.Bytes;
        if (n.EndsWith("_seconds")) return MetricUnits.Seconds;
        if (n.EndsWith("_ms")) return MetricUnits.Milliseconds;
        if (n.EndsWith("_mhz")) return MetricUnits.Megahertz;
        if (n.EndsWith(".up") || n.EndsWith("_up") || n.EndsWith(".powered_on")) return MetricUnits.Boolean;
        return MetricUnits.Count;
    }
}

/// <summary>Canonical, order-independent encoding of metric dimensions. Part of a sample's identity.</summary>
public static class DimensionKey
{
    public static string Create(IReadOnlyDictionary<string, string>? dimensions)
    {
        if (dimensions is null || dimensions.Count == 0) return "";
        var sb = new StringBuilder();
        foreach (var kv in dimensions.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (sb.Length > 0) sb.Append('|');
            sb.Append(Escape(kv.Key)).Append('=').Append(Escape(kv.Value));
        }
        return sb.ToString();
    }

    public static Dictionary<string, string> Parse(string key)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(key)) return result;
        var name = new StringBuilder();
        var value = new StringBuilder();
        var current = name;
        for (var i = 0; i < key.Length; i++)
        {
            var c = key[i];
            if (c == '\\' && i + 1 < key.Length) current.Append(key[++i]);
            else if (c == '=' && current == name) current = value;
            else if (c == '|') { result[name.ToString()] = value.ToString(); name.Clear(); value.Clear(); current = name; }
            else current.Append(c);
        }
        result[name.ToString()] = value.ToString();
        return result;
    }

    /// <summary>True when every dimension in <paramref name="fragment"/> is present in <paramref name="key"/> with the same value.</summary>
    public static bool Includes(string key, string fragment)
    {
        var actual = Parse(key);
        return Parse(fragment).All(w => actual.TryGetValue(w.Key, out var v) && v == w.Value);
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("|", "\\|").Replace("=", "\\=");
}
