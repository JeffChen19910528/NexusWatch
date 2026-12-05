using NexusWatch.Contracts;

namespace NexusWatch.Server.Services;

/// <summary>Accepts one agent batch: validates each sample, stores the valid ones and applies the inventory.</summary>
public sealed class MetricIngestionService(
    MetricWriter writer, InventoryService inventory, SettingsService settingsService, TimeProvider clock,
    IConfiguration configuration, ILogger<MetricIngestionService> logger)
{
    /// <summary>Far above what one host reports (a large virtualisation host needs a few thousand).</summary>
    private const int DefaultMaxSeries = 10_000;

    public async Task<(MetricBatchResponse? Response, ServiceError? Error)> IngestAsync(
        Guid deviceId, MetricBatchRequest request, CancellationToken ct)
    {
        if (request.Samples is null) return (null, ServiceError.Invalid("samples is required."));
        if (request.Samples.Count > ProtocolLimits.MaxSamplesPerBatch)
            return (null, ServiceError.Invalid($"A batch may contain at most {ProtocolLimits.MaxSamplesPerBatch} samples."));

        var now = clock.GetUtcNow();
        var maxAge = TimeSpan.FromDays((await settingsService.GetAsync(ct)).RawRetentionDays) - TimeSpan.FromHours(1);
        var valid = new List<MetricSampleDto>(request.Samples.Count);
        var reasons = new HashSet<string>();
        var rejected = 0;
        foreach (var sample in request.Samples)
        {
            var reason = sample is null ? "empty sample" : MetricValidator.Validate(sample, now, maxAge);
            if (reason is null) valid.Add(sample!);
            else { rejected++; if (reasons.Count < 10) reasons.Add(reason); }
        }

        var maxSeries = configuration.GetValue("Agents:MaxSeriesPerAgent", DefaultMaxSeries);
        var (accepted, overLimit) = await writer.WriteAgentAsync(deviceId, valid, maxSeries, ct);
        if (overLimit > 0)
        {
            var reason = $"new series refused: limit of {maxSeries} series per agent, or first sample older than one day";
            reasons.Add(reason);
            logger.LogWarning("Device {DeviceId}: {Count} sample(s) refused, {Reason}", deviceId, overLimit, reason);
        }
        if (request.Inventory is { } snapshot) await inventory.ApplyAsync(deviceId, AgentPayload.Normalize(snapshot), ct);
        return (new MetricBatchResponse(accepted, valid.Count - overLimit - accepted, rejected + overLimit, [.. reasons]), null);
    }
}
