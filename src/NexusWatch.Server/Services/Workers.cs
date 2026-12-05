using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed class WorkerHealth(TimeProvider clock) : IHealthCheck
{
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, TimeSpan Interval, string? Error)> _runs = new();

    public void Report(string worker, TimeSpan interval, string? error) => _runs[worker] = (clock.GetUtcNow(), interval, error);

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow();
        var problems = _runs
            .Where(r => r.Value.Error is not null || now - r.Value.At > r.Value.Interval * 5 + TimeSpan.FromMinutes(2))
            .Select(r => r.Key).ToList();
        return Task.FromResult(problems.Count == 0
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Degraded($"Background workers failing or stalled: {string.Join(", ", problems)}"));
    }
}

public sealed class DatabaseHealth(IServiceScopeFactory scopes) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NexusDbContext>();
        return await db.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Database is unreachable.");
    }
}

/// <summary>Runs a unit of work on an interval, independent of any browser session. Failures never stop the loop.</summary>
public abstract class PeriodicWorker(IServiceScopeFactory scopes, WorkerHealth health, ILogger logger) : BackgroundService
{
    protected abstract TimeSpan Interval { get; }
    protected abstract Task RunAsync(IServiceProvider services, CancellationToken ct);

    /// <summary>A cycle longer than its interval means the server no longer keeps up with the fleet.</summary>
    private void ReportDuration(TimeSpan elapsed)
    {
        if (elapsed > Interval)
            logger.LogWarning("{Worker} cycle took {Elapsed:0} ms, longer than its {Interval:0} s interval",
                GetType().Name, elapsed.TotalMilliseconds, Interval.TotalSeconds);
        else logger.LogDebug("{Worker} cycle took {Elapsed:0} ms", GetType().Name, elapsed.TotalMilliseconds);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var started = Stopwatch.GetTimestamp();
                    await RunAsync(scope.ServiceProvider, stoppingToken);
                    ReportDuration(Stopwatch.GetElapsedTime(started));
                    health.Report(GetType().Name, Interval, null);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "{Worker} cycle failed", GetType().Name);
                    health.Report(GetType().Name, Interval, ex.Message);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}

public sealed class MonitoringWorker(IServiceScopeFactory s, WorkerHealth h, ILogger<MonitoringWorker> l) : PeriodicWorker(s, h, l)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(10);
    protected override async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        // Separate scopes, so the evaluation does not drag along every device the status refresh tracked.
        await using (var status = services.CreateAsyncScope())
            await status.ServiceProvider.GetRequiredService<DeviceStatusService>().RefreshAsync(ct);
        await services.GetRequiredService<AlertEngine>().EvaluateAsync(ct);
    }
}

public sealed class AgentlessWorker(IServiceScopeFactory s, WorkerHealth h, ILogger<AgentlessWorker> l) : PeriodicWorker(s, h, l)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(5);
    protected override Task RunAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AgentlessMonitor>().RunDueAsync(ct);
}

public sealed class NotificationWorker(IServiceScopeFactory s, WorkerHealth h, ILogger<NotificationWorker> l) : PeriodicWorker(s, h, l)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(5);
    protected override Task RunAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<NotificationService>().DispatchAsync(ct);
}

public sealed class RollupWorker(IServiceScopeFactory s, WorkerHealth h, ILogger<RollupWorker> l) : PeriodicWorker(s, h, l)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(60);
    protected override Task RunAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<DataMaintenanceService>().RollupAsync(ct);
}

public sealed class RetentionWorker(IServiceScopeFactory s, WorkerHealth h, ILogger<RetentionWorker> l) : PeriodicWorker(s, h, l)
{
    protected override TimeSpan Interval => TimeSpan.FromMinutes(15);
    protected override Task RunAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<DataMaintenanceService>().ApplyRetentionAsync(ct);
}
