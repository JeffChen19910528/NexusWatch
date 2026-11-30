namespace NexusWatch.Server.Services;

public enum AgentlessCheckKind { Probe, Snmp, Hypervisor }

/// <summary>
/// One kind of check that the server performs itself. To add another kind, implement this, add a value to
/// <see cref="AgentlessCheckKind"/> and register it; the scheduler does not change.
/// </summary>
public interface IAgentlessCheck
{
    /// <summary>Ids of the enabled targets whose interval has elapsed.</summary>
    Task<List<Guid>> FindDueAsync(DateTimeOffset now, CancellationToken ct);

    /// <summary>Runs the check for one target and records the outcome. A target that no longer exists is ignored.</summary>
    Task RunAsync(Guid targetId, CancellationToken ct);
}

internal static class Schedule
{
    public static bool IsDue(DateTimeOffset? lastRun, int intervalSeconds, DateTimeOffset now) =>
        lastRun is null || now - lastRun >= TimeSpan.FromSeconds(intervalSeconds);
}
