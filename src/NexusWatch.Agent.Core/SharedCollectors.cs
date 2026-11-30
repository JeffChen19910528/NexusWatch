using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Options;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Core;

/// <summary>Turns successive cumulative readings into per-second rates.</summary>
public sealed class RateTracker
{
    private readonly Dictionary<string, (double Value, DateTimeOffset At)> _previous = [];

    /// <returns>Null on the first reading or after a counter reset, never a fabricated zero.</returns>
    public double? Rate(string key, double value, DateTimeOffset at)
    {
        var had = _previous.TryGetValue(key, out var last);
        _previous[key] = (value, at);
        if (!had || at <= last.At || value < last.Value) return null;
        return (value - last.Value) / (at - last.At).TotalSeconds;
    }
}

public sealed record InterfaceReading(
    string Name, string? Description, bool Up, long? SpeedBitsPerSec, string? MacAddress, List<string> IpAddresses,
    long? RxBytes, long? TxBytes, long? RxPackets, long? TxPackets, long? RxErrors, long? TxErrors, long? RxDrops, long? TxDrops);

public interface INetworkCounterSource
{
    IReadOnlyList<InterfaceReading> Read();
}

public sealed class NetworkCollector(INetworkCounterSource source, TimeProvider clock) : INetworkMetricsCollector
{
    private readonly RateTracker _rates = new();
    public string Name => "network";

    public Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken cancellationToken)
    {
        var at = clock.GetUtcNow();
        var readings = source.Read();
        var result = new CollectionResult();
        result.Inventory = new InventoryDto
        {
            NetworkInterfaces = readings.Select(r => new NetworkInterfaceDto(
                r.Name, r.Description, r.Up ? "Up" : "Down", r.SpeedBitsPerSec, r.MacAddress, r.IpAddresses)).ToList(),
        };
        foreach (var r in readings)
        {
            var dim = ("interface", r.Name);
            result.Add(M.NetUp, r.Up ? 1 : 0, at, dim);
            if (r.SpeedBitsPerSec is { } speed) result.Add(M.NetSpeed, speed, at, dim);
            else if (r.Up) result.Missing(M.NetSpeed, CollectorState.Unsupported, "The adapter does not report a link speed.", r.Name);

            void Rate(string metric, long? counter)
            {
                if (counter is { } value && _rates.Rate($"{r.Name}/{metric}", value, at) is { } rate) result.Add(metric, rate, at, dim);
            }
            void Total(string metric, long? counter)
            {
                if (counter is { } value) result.Add(metric, value, at, dim);
                else result.Missing(metric, CollectorState.Unsupported, "The platform does not expose this counter.", r.Name);
            }
            Rate(M.NetRxBps, r.RxBytes);
            Rate(M.NetTxBps, r.TxBytes);
            Rate(M.NetRxPackets, r.RxPackets);
            Rate(M.NetTxPackets, r.TxPackets);
            Total(M.NetRxErrors, r.RxErrors);
            Total(M.NetTxErrors, r.TxErrors);
            Total(M.NetRxDrops, r.RxDrops);
            Total(M.NetTxDrops, r.TxDrops);
        }
        if (readings.Count == 0) return Task.FromResult(CollectionResult.Failed(CollectorState.Error, "No network interfaces were found."));
        return Task.FromResult(result);
    }
}

/// <summary>Top processes by CPU and memory. CPU needs two readings, so it is empty on the first run.</summary>
public sealed class ProcessCollector(IOptions<AgentOptions> options, TimeProvider clock) : ISystemMetricsCollector
{
    private Dictionary<(int, string), TimeSpan> _previous = [];
    private DateTimeOffset _previousAt;

    public string Name => "processes";
    public TimeSpan? MinimumInterval => TimeSpan.FromSeconds(25);

    public Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken cancellationToken)
    {
        if (!options.Value.CollectProcesses)
            return Task.FromResult(CollectionResult.Failed(CollectorState.NotConfigured, "Process collection is disabled in the agent configuration."));

        var at = clock.GetUtcNow();
        var elapsed = at - _previousAt;
        var times = new Dictionary<(int, string), TimeSpan>();
        var list = new List<ProcessDto>();
        var denied = 0;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var name = process.ProcessName;
                    long? memory = process.WorkingSet64;
                    int? threads = null;
                    try { threads = process.Threads.Count; }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }

                    double? cpu = null;
                    try
                    {
                        var total = process.TotalProcessorTime;
                        times[(process.Id, name)] = total;
                        if (_previous.TryGetValue((process.Id, name), out var before) && elapsed > TimeSpan.Zero && total >= before)
                            cpu = Math.Min(100, (total - before).TotalMilliseconds * 100 / elapsed.TotalMilliseconds / Environment.ProcessorCount);
                    }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { denied++; }
                    list.Add(new ProcessDto(process.Id, name, cpu, memory, threads));
                }
                catch (InvalidOperationException) { /* the process exited while being read */ }
            }
        }
        _previous = times;
        _previousAt = at;

        var top = options.Value.TopProcessCount;
        var selected = list.OrderByDescending(p => p.CpuPercent ?? -1).Take(top / 2)
            .Concat(list.OrderByDescending(p => p.WorkingSetBytes ?? 0).Take(top))
            .DistinctBy(p => p.Pid).Take(Math.Min(top, ProtocolLimits.MaxProcesses)).ToList();

        var result = new CollectionResult { Inventory = new InventoryDto { Processes = selected } };
        if (denied > 0)
            result.Missing("process.cpu_percent", CollectorState.PermissionDenied,
                $"CPU time of {denied} process(es) is not readable by the agent's account.");
        return Task.FromResult(result);
    }
}

/// <summary>Keeps a switched-off collector visible with an explicit reason.</summary>
public sealed class DisabledCollector(string name, string reason) : ICollector
{
    public string Name => name;
    public Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken cancellationToken) =>
        Task.FromResult(CollectionResult.Failed(CollectorState.NotConfigured, reason));
}