using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace NexusWatch.Agent.Core;

public sealed class CollectionService(CollectionRunner runner, DiskBuffer buffer, AgentState state, ILogger<CollectionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            try
            {
                foreach (var batch in await runner.CollectAsync(stoppingToken)) buffer.Enqueue(batch);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Collection cycle failed");
            }
            var wait = state.CollectionInterval - (DateTime.UtcNow - started);
            try { await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
