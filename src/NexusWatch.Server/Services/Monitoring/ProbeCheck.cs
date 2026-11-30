using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Monitoring;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

/// <summary>Endpoint checks: ICMP, TCP, HTTP, DNS and SQL Server.</summary>
public sealed class ProbeCheck(NexusDbContext db, IProbeRunner runner, MetricWriter writer, TimeProvider clock) : IAgentlessCheck
{
    public async Task<List<Guid>> FindDueAsync(DateTimeOffset now, CancellationToken ct) =>
        (await db.Probes.AsNoTracking().Where(p => p.Enabled && p.Device!.Enabled)
            .Select(p => new { p.Id, p.LastRun, p.IntervalSeconds }).ToListAsync(ct))
        .Where(p => Schedule.IsDue(p.LastRun, p.IntervalSeconds, now)).Select(p => p.Id).ToList();

    public async Task RunAsync(Guid targetId, CancellationToken ct)
    {
        var probe = await db.Probes.FirstOrDefaultAsync(p => p.Id == targetId, ct);
        if (probe is null) return;

        var kind = Enum.Parse<ProbeKind>(probe.Type.ToString());
        var result = await runner.RunAsync(
            new ProbeSpec(kind, probe.Target, probe.Port, probe.Expectation, probe.TimeoutMs, probe.Retries), ct);
        var at = clock.GetUtcNow();

        if (result.Supported && StateChanged(probe.LastUp, result.Up)) db.DeviceEvents.Add(TransitionEvent(probe, result, at));
        Record(probe, result, at);
        await db.SaveChangesAsync(ct);

        // An unusable check records why but publishes no sample: it must not claim the target is down.
        if (result.Supported) await writer.WriteAsync(probe.DeviceId, Samples(probe, result, at), ct);
    }

    /// <summary>A first successful result is not news; a first failure is.</summary>
    private static bool StateChanged(bool? previous, bool up) => previous != up && (previous is not null || !up);

    private static DeviceEvent TransitionEvent(MonitoredProbe probe, ProbeResult result, DateTimeOffset at) => new()
    {
        DeviceId = probe.DeviceId, Source = $"Probe: {probe.Name}", Level = result.Up ? "Information" : "Error",
        Message = Redactor.Redact(result.Up ? $"Check recovered: {result.Message}" : $"Check failed: {result.Message}"),
        Timestamp = at, SourceKey = $"probe:{probe.Id}:{at.UtcTicks}",
    };

    private static void Record(MonitoredProbe probe, ProbeResult result, DateTimeOffset at)
    {
        probe.LastRun = at;
        probe.LastUp = result.Supported ? result.Up : null;
        probe.LastResponseMs = result.Supported ? result.ResponseMs : null;
        probe.LastPacketLossPercent = result.Supported ? result.PacketLossPercent : null;
        probe.LastMessage = Redactor.Redact(result.Message);
        if (result is { Supported: true, Up: true }) probe.LastSuccess = at;
    }

    private static List<MetricSampleDto> Samples(MonitoredProbe probe, ProbeResult result, DateTimeOffset at)
    {
        var dims = SeriesKeys.ProbeDimensions(probe);
        var samples = new List<MetricSampleDto> { MetricSampleDto.Of(M.ProbeUp, result.Up ? 1 : 0, at, dims) };
        if (result.ResponseMs is { } ms) samples.Add(MetricSampleDto.Of(M.ProbeResponse, ms, at, dims));
        if (result.PacketLossPercent is { } loss) samples.Add(MetricSampleDto.Of(M.ProbePacketLoss, loss, at, dims));
        return samples;
    }
}
