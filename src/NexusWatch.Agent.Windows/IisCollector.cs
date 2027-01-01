using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Extensions.Options;
using Microsoft.Web.Administration;
using NexusWatch.Agent.Core;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Windows;

public sealed record IisConfiguration(List<IisSiteDto> Sites, List<IisAppPoolDto> Pools);

public sealed record IisCounters(
    Dictionary<string, int> PoolStates,
    Dictionary<string, (double? Connections, double? RequestsPerSec)> Sites,
    List<(int Pid, string Pool)> Workers);

public interface IIisEnvironment
{
    /// <returns>The W3SVC service status, or null when IIS is not installed.</returns>
    string? ServerStatus();
    /// <summary>Throws <see cref="UnauthorizedAccessException"/> without permission to read IIS configuration.</summary>
    IisConfiguration ReadConfiguration();
    IisCounters ReadCounters();
    (long? WorkingSetBytes, TimeSpan? CpuTime) ReadProcess(int pid);
}

/// <summary>
/// IIS monitoring through Microsoft.Web.Administration and performance counters. Strictly read-only: it never
/// commits configuration and never calls Start, Stop or Recycle.
/// </summary>
public sealed class IisCollector(IIisEnvironment iis, IOptions<AgentOptions> options, TimeProvider clock) : IIISMetricsCollector
{
    private readonly Dictionary<int, (TimeSpan Cpu, DateTimeOffset At)> _cpu = [];
    public string Name => "iis";

    public Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken cancellationToken)
    {
        if (!options.Value.Iis.Enabled)
            return Task.FromResult(CollectionResult.Failed(CollectorState.NotConfigured, "IIS monitoring is disabled in the agent configuration."));

        var status = iis.ServerStatus();
        if (status is null)
        {
            var missing = CollectionResult.Failed(CollectorState.Unsupported, "IIS is not installed on this server.");
            missing.Inventory = new InventoryDto { Iis = new IisInventoryDto(false, "NotInstalled", [], []) };
            return Task.FromResult(missing);
        }

        var result = new CollectionResult();
        IisConfiguration? configuration = null;
        try { configuration = iis.ReadConfiguration(); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException or ServerManagerException)
        {
            var reason = "IIS configuration cannot be read by the agent account, so sites, bindings, pool identities and site state "
                         + "are unavailable. See docs/WINDOWS_AGENT_GUIDE.md. " + ex.Message.Trim().Split('\n')[^1];
            var state = ex is UnauthorizedAccessException || ex.Message.Contains("permission", StringComparison.OrdinalIgnoreCase)
                ? CollectorState.PermissionDenied : CollectorState.Error;
            result.Missing(M.IisSiteUp, state, reason);
            result.State = CollectorState.Partial;
            result.Message = reason;
        }

        IisCounters? counters = null;
        try { counters = iis.ReadCounters(); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        {
            result.Missing(M.IisPoolUp, CollectorState.Error, $"IIS performance counters are unavailable: {ex.Message}");
        }

        if (configuration is null && counters is null)
        {
            var failed = CollectionResult.Failed(CollectorState.PermissionDenied, result.Message ?? "Neither IIS configuration nor counters are readable.");
            failed.Inventory = new InventoryDto { Iis = new IisInventoryDto(true, status, [], []) };
            return Task.FromResult(failed);
        }

        var at = clock.GetUtcNow();
        var sites = configuration?.Sites ?? [];

        // Without configuration access, pool states still come from the APP_POOL_WAS counter.
        var pools = configuration?.Pools ?? PoolsFromCounters(counters!);

        // Runtime state can be unreadable even when configuration is readable; the WAS counter still knows it.
        if (counters is not null)
            pools = pools.Select(p => p.State == "Unknown" && counters.PoolStates.TryGetValue(p.Name, out var value)
                ? p with { State = PoolStateName(value) } : p).ToList();

        var seenPids = new HashSet<int>();
        var enrichedPools = new List<IisAppPoolDto>();
        foreach (var pool in pools)
        {
            var dim = ("apppool", pool.Name);
            var workers = new List<IisWorkerDto>();
            foreach (var worker in pool.Workers)
            {
                seenPids.Add(worker.Pid);
                var (memory, cpuTime) = iis.ReadProcess(worker.Pid);
                double? percent = null;
                if (cpuTime is { } total)
                {
                    if (_cpu.TryGetValue(worker.Pid, out var before) && at > before.At && total >= before.Cpu)
                        percent = Math.Min(100, (total - before.Cpu).TotalSeconds * 100 / (at - before.At).TotalSeconds / Environment.ProcessorCount);
                    _cpu[worker.Pid] = (total, at);
                }
                else result.Missing(M.IisPoolCpu, CollectorState.PermissionDenied, $"CPU time of worker process {worker.Pid} is not readable.", pool.Name);
                workers.Add(new IisWorkerDto(worker.Pid, memory, percent));
            }
            enrichedPools.Add(pool with { Workers = workers });

            if (pool.State == "Unknown") result.Missing(M.IisPoolUp, CollectorState.Error, "The application pool state is unknown.", pool.Name);
            else result.Add(M.IisPoolUp, pool.State == "Started" ? 1 : 0, at, dim);
            result.Add(M.IisPoolWorkers, workers.Count, at, dim);
            if (workers.Count > 0 && workers.All(w => w.WorkingSetBytes is not null))
                result.Add(M.IisPoolMemory, workers.Sum(w => w.WorkingSetBytes!.Value), at, dim);
            if (workers.Count > 0 && workers.All(w => w.CpuPercent is not null))
                result.Add(M.IisPoolCpu, Math.Min(100, workers.Sum(w => w.CpuPercent!.Value)), at, dim);
        }
        foreach (var pid in _cpu.Keys.Where(k => !seenPids.Contains(k)).ToList()) _cpu.Remove(pid);

        foreach (var site in sites)
        {
            if (site.State == "Unknown") result.Missing(M.IisSiteUp, CollectorState.Error, "The site state could not be read.", site.Name);
            else result.Add(M.IisSiteUp, site.State == "Started" ? 1 : 0, at, ("site", site.Name));
        }
        foreach (var (name, values) in counters?.Sites ?? [])
        {
            if (values.Connections is { } connections) result.Add(M.IisConnections, connections, at, ("site", name));
            if (values.RequestsPerSec is { } rate) result.Add(M.IisRequestsPerSec, rate, at, ("site", name));
        }
        if (counters is { Sites.Count: 0 })
            result.Missing(M.IisRequestsPerSec, CollectorState.Unsupported, "The Web Service counter currently exposes no per-site instances.");

        result.Inventory = new InventoryDto { Iis = new IisInventoryDto(true, status, sites, enrichedPools) };
        return Task.FromResult(result);
    }

    private static List<IisAppPoolDto> PoolsFromCounters(IisCounters counters)
    {
        var workers = counters.Workers.ToLookup(w => w.Pool, w => new IisWorkerDto(w.Pid, null, null), StringComparer.OrdinalIgnoreCase);
        return counters.PoolStates
            .Select(p => new IisAppPoolDto(p.Key, PoolStateName(p.Value), null, null, null, null, workers[p.Key].ToList())).ToList();
    }

    /// <summary>Values of the APP_POOL_WAS "Current Application Pool State" counter.</summary>
    public static string PoolStateName(int value) => value switch
    {
        1 => "Uninitialized", 2 => "Initialized", 3 => "Started", 4 => "Stopping", 5 => "Stopped",
        6 => "ShutdownPending", 7 => "DeletePending", _ => "Unknown",
    };
}

public sealed class WindowsIisEnvironment : IIisEnvironment, IDisposable
{
    private readonly Dictionary<string, PerformanceCounter> _counters = [];

    public string? ServerStatus()
    {
        try
        {
            using var service = new ServiceController("W3SVC");
            return service.Status.ToString();
        }
        catch (InvalidOperationException) { return null; }
    }

    public IisConfiguration ReadConfiguration()
    {
        using var manager = new ServerManager(readOnly: true, applicationHostConfigurationPath: null);
        var pools = manager.ApplicationPools.Select(p => new IisAppPoolDto(
            p.Name, Safe(() => p.State.ToString()),
            p.ProcessModel.IdentityType.ToString(),
            // Only the account name. The password attribute is deliberately never read.
            p.ProcessModel.IdentityType == ProcessModelIdentityType.SpecificUser ? p.ProcessModel.UserName : null,
            p.ManagedRuntimeVersion, p.ManagedPipelineMode.ToString(),
            SafeWorkers(p))).ToList();
        var sites = manager.Sites.Select(s => new IisSiteDto(
            s.Name, s.Id, Safe(() => s.State.ToString()),
            s.Bindings.Select(b => new IisBindingDto(b.Protocol, b.BindingInformation)).ToList(),
            s.Applications.FirstOrDefault(a => a.Path == "/")?.ApplicationPoolName)).ToList();
        return new IisConfiguration(sites, pools);
    }

    private static string Safe(Func<string> read)
    {
        try { return read(); }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ServerManagerException) { return "Unknown"; }
    }

    private static List<IisWorkerDto> SafeWorkers(ApplicationPool pool)
    {
        try { return pool.WorkerProcesses.Select(w => new IisWorkerDto(w.ProcessId, null, null)).ToList(); }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ServerManagerException) { return []; }
    }

    public IisCounters ReadCounters()
    {
        var states = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var instance in Instances("APP_POOL_WAS"))
            if (Read("APP_POOL_WAS", "Current Application Pool State", instance) is { } v) states[instance] = (int)v;

        var sites = new Dictionary<string, (double?, double?)>();
        foreach (var instance in Instances("Web Service"))
            sites[instance] = (Read("Web Service", "Current Connections", instance), Read("Web Service", "Total Method Requests/sec", instance));

        var workers = new List<(int, string)>();
        if (PerformanceCounterCategory.Exists("W3SVC_W3WP"))
            foreach (var instance in Instances("W3SVC_W3WP"))
            {
                var parts = instance.Split('_', 2);
                if (parts.Length == 2 && int.TryParse(parts[0], out var pid)) workers.Add((pid, parts[1]));
            }
        return new IisCounters(states, sites, workers);
    }

    private static IEnumerable<string> Instances(string category) =>
        new PerformanceCounterCategory(category).GetInstanceNames().Where(n => n != "_Total");

    private double? Read(string category, string name, string instance)
    {
        var key = $"{category}\\{name}\\{instance}";
        try
        {
            if (!_counters.TryGetValue(key, out var counter))
            {
                counter = new PerformanceCounter(category, name, instance, readOnly: true);
                counter.NextValue();
                _counters[key] = counter;
                // A rate counter's first sample is meaningless; report it from the next cycle.
                if (name.EndsWith("/sec", StringComparison.Ordinal)) return null;
            }
            return counter.NextValue();
        }
        catch (InvalidOperationException)
        {
            _counters.Remove(key);
            return null;
        }
    }

    public (long?, TimeSpan?) ReadProcess(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            long? memory = process.WorkingSet64;
            try { return (memory, process.TotalProcessorTime); }
            catch (Win32Exception) { return (memory, null); }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return (null, null); }
    }

    public void Dispose()
    {
        foreach (var counter in _counters.Values) counter.Dispose();
    }
}
