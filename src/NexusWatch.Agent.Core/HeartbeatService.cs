using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Core;

/// <summary>Once registered, sends heartbeats and applies the returned policy.</summary>
public sealed class HeartbeatService(
    IAgentControlChannel server, AgentRegistrar registrar, AgentState state, DiskBuffer buffer,
    ILogger<HeartbeatService> logger) : BackgroundService
{
    private readonly ExponentialBackoff _backoff = new(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(2));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            await registrar.EnsureRegisteredAsync(stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
                await Task.Delay(await BeatAsync(stoppingToken), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    /// <returns>How long to wait before the next heartbeat.</returns>
    public async Task<TimeSpan> BeatAsync(CancellationToken ct)
    {
        try
        {
            var response = await server.HeartbeatAsync(new HeartbeatRequest(
                AgentInfo.Version, DateTimeOffset.UtcNow, buffer.Count, buffer.Dropped, state.LastSuccessfulCollection,
                [.. state.Collectors.Values.OrderBy(c => c.Collector)], AgentInfo.IpAddresses()), ct);
            state.Policy = response.Policy;
            _backoff.Reset();
            if (response.RotateCredential) await server.RotateCredentialAsync(ct);
            return TimeSpan.FromSeconds(Math.Clamp(response.Policy.HeartbeatIntervalSeconds, 5, 300));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var wait = _backoff.Next();
            logger.LogWarning("Heartbeat failed: {Reason}. Retrying in {Seconds:0} s", ex.GetBaseException().Message, wait.TotalSeconds);
            return wait;
        }
    }
}
