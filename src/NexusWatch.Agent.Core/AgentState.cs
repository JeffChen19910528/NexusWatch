using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Core;

/// <summary>State shared by the collection, delivery and heartbeat loops.</summary>
public sealed class AgentState(IOptions<AgentOptions> options)
{
    private volatile AgentPolicy _policy = new(30, null, []);
    public AgentPolicy Policy { get => _policy; set => _policy = value; }
    public ConcurrentDictionary<string, CollectorStatusDto> Collectors { get; } = new();
    public DateTimeOffset? LastSuccessfulCollection { get; set; }

    public TimeSpan CollectionInterval =>
        TimeSpan.FromSeconds(Math.Clamp(Policy.CollectionIntervalSeconds ?? options.Value.CollectionIntervalSeconds, 5, 3600));

    public AgentPolicy EffectivePolicy => Policy with
    {
        WatchedServices = Policy.WatchedServices.Concat(options.Value.WatchedServices).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
    };
}
