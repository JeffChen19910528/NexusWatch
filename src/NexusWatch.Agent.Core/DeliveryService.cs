using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Core;

/// <summary>Drains the buffer oldest-first, backing off exponentially while the server is unreachable.</summary>
public sealed class DeliveryService(DiskBuffer buffer, IMetricPublisher publisher, AgentSession session, ILogger<DeliveryService> logger) : BackgroundService
{
    private readonly ExponentialBackoff _backoff = new(TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(5));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var wait = await DeliverNextAsync(stoppingToken);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    /// <returns>How long to wait before the next attempt.</returns>
    public async Task<TimeSpan> DeliverNextAsync(CancellationToken ct)
    {
        if (session.Identity is null || buffer.Peek() is not { } next) return TimeSpan.FromSeconds(1);
        var outcome = await publisher.PublishAsync(next.Batch, ct);
        switch (outcome)
        {
            case PublishOutcome.Delivered:
                buffer.Remove(next.Id);
                _backoff.Reset();
                return TimeSpan.FromMilliseconds(100);
            case PublishOutcome.Discard:
                logger.LogError("The server permanently rejected a batch; it was discarded");
                buffer.Remove(next.Id);
                return TimeSpan.FromSeconds(1);
            case PublishOutcome.Unauthorized:
                logger.LogError("The server rejected this agent's credential. If it was revoked, re-enroll the agent");
                return _backoff.Next();
            default:
                var delay = _backoff.Next();
                logger.LogInformation("Retrying in {Seconds:0} s ({Buffered} batch(es) buffered)", delay.TotalSeconds, buffer.Count);
                return delay;
        }
    }
}
