namespace NexusWatch.Server.Services;

/// <summary>Schedules the server's own checks. Each run gets its own scope, so checks never share a DbContext.</summary>
public sealed class AgentlessMonitor(IServiceScopeFactory scopes, TimeProvider clock, ILogger<AgentlessMonitor> logger)
{
    private const int Parallelism = 10;

    public async Task RunDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = new List<(AgentlessCheckKind Kind, Guid Id)>();
        await using (var scope = scopes.CreateAsyncScope())
        {
            foreach (var kind in Enum.GetValues<AgentlessCheckKind>())
                due.AddRange((await Resolve(scope, kind).FindDueAsync(now, ct)).Select(id => (kind, id)));
        }

        await Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = ct },
            async (job, _) =>
            {
                try { await RunAsync(job.Kind, job.Id, ct); }
                catch (Exception ex) when (!ct.IsCancellationRequested) { logger.LogError(ex, "Agentless check failed unexpectedly"); }
            });
    }

    public async Task RunAsync(AgentlessCheckKind kind, Guid targetId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await Resolve(scope, kind).RunAsync(targetId, ct);
    }

    private static IAgentlessCheck Resolve(AsyncServiceScope scope, AgentlessCheckKind kind) =>
        scope.ServiceProvider.GetRequiredKeyedService<IAgentlessCheck>(kind);
}
