namespace NexusWatch.Contracts;

/// <summary>Output of one collector run. Failures are data: they carry a state and a diagnostic.</summary>
public sealed class CollectionResult
{
    public List<MetricSampleDto> Samples { get; } = [];
    public InventoryDto Inventory { get; set; } = new();
    public CollectorState State { get; set; } = CollectorState.Ok;
    public string? Message { get; set; }
    public List<UnavailableMetricDto> Unavailable { get; } = [];

    public void Add(string metric, double value, DateTimeOffset ts, params (string, string)[] dims)
    {
        if (double.IsFinite(value)) Samples.Add(MetricSampleDto.Of(metric, value, ts, dims));
    }

    /// <summary>Records a metric that could not be obtained; the collector becomes at best Partial.</summary>
    public void Missing(string metric, CollectorState state, string message, string? target = null)
    {
        Unavailable.Add(new UnavailableMetricDto(metric, state, message, target));
        if (State == CollectorState.Ok)
        {
            State = CollectorState.Partial;
            Message ??= "Some metrics are unavailable.";
        }
    }

    public static CollectionResult Failed(CollectorState state, string message) => new() { State = state, Message = message };
}

public sealed record CollectionContext(AgentPolicy Policy);

public interface ICollector
{
    string Name { get; }
    /// <summary>Minimum time between runs; null runs on every collection cycle.</summary>
    TimeSpan? MinimumInterval => null;
    Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken cancellationToken);
}

public interface ISystemMetricsCollector : ICollector;
public interface IIISMetricsCollector : ICollector;
public interface IVirtualMachineCollector : ICollector;
public interface INetworkMetricsCollector : ICollector;
public interface IServiceMetricsCollector : ICollector;

public enum PublishOutcome
{
    Delivered,
    /// <summary>Transient failure: keep the batch and retry with backoff.</summary>
    Retry,
    /// <summary>The server will never accept this batch: discard it.</summary>
    Discard,
    /// <summary>Credential rejected: keep data, back off, and report.</summary>
    Unauthorized,
}

public interface IMetricPublisher
{
    Task<PublishOutcome> PublishAsync(MetricBatchRequest batch, CancellationToken cancellationToken);
}
