using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Core;

/// <summary>Runs every collector, isolating failures so each one is reported rather than silently lost.</summary>
public sealed class CollectionRunner(
    IEnumerable<ICollector> collectors, AgentState state, IOptions<AgentOptions> options, TimeProvider clock, ILogger<CollectionRunner> logger)
{
    private readonly Dictionary<string, Task<CollectionResult>> _running = [];
    private readonly Dictionary<string, DateTimeOffset> _lastStarted = [];

    public async Task<List<MetricBatchRequest>> CollectAsync(CancellationToken ct)
    {
        var startedAt = clock.GetUtcNow();
        var context = new CollectionContext(state.EffectivePolicy);
        var due = collectors.Where(c => c.MinimumInterval is not { } min
            || !_lastStarted.TryGetValue(c.Name, out var last) || startedAt - last >= min).ToList();

        var results = await Task.WhenAll(due.Select(c => RunAsync(c, context, startedAt, ct)));
        var samples = results.SelectMany(r => r.Samples).ToList();
        var inventory = new InventoryDto
        {
            CollectedAt = startedAt,
            System = results.Select(r => r.Inventory.System).FirstOrDefault(v => v is not null),
            Disks = results.Select(r => r.Inventory.Disks).FirstOrDefault(v => v is not null),
            NetworkInterfaces = results.Select(r => r.Inventory.NetworkInterfaces).FirstOrDefault(v => v is not null),
            Processes = results.Select(r => r.Inventory.Processes).FirstOrDefault(v => v is not null),
            Services = results.Select(r => r.Inventory.Services).FirstOrDefault(v => v is not null),
            Iis = results.Select(r => r.Inventory.Iis).FirstOrDefault(v => v is not null),
            Hypervisors = results.Select(r => r.Inventory.Hypervisors).FirstOrDefault(v => v is not null),
            Events = results.SelectMany(r => r.Inventory.Events ?? []).Take(ProtocolLimits.MaxEvents).ToList() is { Count: > 0 } e ? e : null,
        };
        if (samples.Count > 0) state.LastSuccessfulCollection = clock.GetUtcNow();

        var chunks = samples.Chunk(ProtocolLimits.MaxSamplesPerBatch).ToList();
        if (chunks.Count == 0) chunks.Add([]);
        return chunks.Select((chunk, i) => new MetricBatchRequest([.. chunk], i == 0 ? inventory : null)).ToList();
    }

    private async Task<CollectionResult> RunAsync(ICollector collector, CollectionContext context, DateTimeOffset at, CancellationToken ct)
    {
        CollectionResult result;
        try
        {
            if (_running.TryGetValue(collector.Name, out var previous) && !previous.IsCompleted)
            {
                result = CollectionResult.Failed(CollectorState.Error, "The previous run is still hanging; a new one was not started.");
            }
            else
            {
                _lastStarted[collector.Name] = at;
                var timeout = TimeSpan.FromSeconds(Math.Max(1, options.Value.CollectorTimeoutSeconds));
                // Task.Run so that blocking platform APIs cannot stall the other collectors.
                var task = Task.Run(() => collector.CollectAsync(context, ct), ct);
                lock (_running) _running[collector.Name] = task;
                result = await task.WaitAsync(timeout, ct);
            }
        }
        catch (TimeoutException)
        {
            result = CollectionResult.Failed(CollectorState.Error, $"Timed out after {options.Value.CollectorTimeoutSeconds} s.");
        }
        catch (UnauthorizedAccessException ex)
        {
            result = CollectionResult.Failed(CollectorState.PermissionDenied, ex.Message);
        }
        catch (PlatformNotSupportedException ex)
        {
            result = CollectionResult.Failed(CollectorState.Unsupported, ex.Message);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Collector {Collector} failed", collector.Name);
            result = CollectionResult.Failed(CollectorState.Error, ex.GetBaseException().Message);
        }

        var succeeded = result.State is CollectorState.Ok or CollectorState.Partial;
        var lastSuccess = succeeded ? at : state.Collectors.GetValueOrDefault(collector.Name)?.LastSuccess;
        var message = result.State == CollectorState.Ok ? result.Message : result.Message ?? "No diagnostic was provided.";
        state.Collectors[collector.Name] = new CollectorStatusDto(collector.Name, result.State, message, at, lastSuccess, result.Unavailable);
        return result;
    }
}
