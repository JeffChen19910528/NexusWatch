using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed record ProbeRequest(
    Guid DeviceId, string Name, ProbeType Type, string Target, int? Port, string? Expectation,
    int IntervalSeconds, int TimeoutMs, int Retries, bool Enabled);

public sealed class ProbeConfigurationService(NexusDbContext db, SeriesRetirementService retirement, AuditService audit)
{
    private const string MissingDevice = "The device does not exist.";
    private const string DuplicateName = "This device already has a check with that name.";

    public async Task<(Guid Id, ServiceError? Error)> CreateAsync(ProbeRequest r, CancellationToken ct)
    {
        if (!await db.Devices.AnyAsync(d => d.Id == r.DeviceId, ct)) return (default, ServiceError.Invalid(MissingDevice));
        if (await db.Probes.AnyAsync(p => p.DeviceId == r.DeviceId && p.Name == r.Name.Trim(), ct))
            return (default, ServiceError.Conflict(DuplicateName));
        var probe = new MonitoredProbe();
        Apply(probe, r);
        db.Probes.Add(probe);
        audit.Add("probe.create", "probe", probe.Id, $"{probe.Type} {probe.Name} {probe.Target}:{probe.Port}");
        await db.SaveChangesAsync(ct);
        return (probe.Id, null);
    }

    public async Task<ServiceError?> UpdateAsync(Guid id, ProbeRequest r, CancellationToken ct)
    {
        var probe = await db.Probes.FindAsync([id], ct);
        if (probe is null) return ServiceError.NotFound;
        if (!await db.Devices.AnyAsync(d => d.Id == r.DeviceId, ct)) return ServiceError.Invalid(MissingDevice);
        if (await db.Probes.AnyAsync(p => p.Id != id && p.DeviceId == r.DeviceId && p.Name == r.Name.Trim(), ct))
            return ServiceError.Conflict(DuplicateName);
        if (probe.Name != r.Name.Trim() || probe.DeviceId != r.DeviceId || probe.Type != r.Type || !r.Enabled)
            await RetireAsync(probe, ct);
        Apply(probe, r);
        audit.Add("probe.update", "probe", id, $"{probe.Type} {probe.Name} {probe.Target}:{probe.Port} enabled={probe.Enabled}");
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<ServiceError?> DeleteAsync(Guid id, CancellationToken ct)
    {
        var probe = await db.Probes.FindAsync([id], ct);
        if (probe is null) return ServiceError.NotFound;
        await RetireAsync(probe, ct);
        db.Probes.Remove(probe);
        audit.Add("probe.delete", "probe", id, probe.Name);
        await db.SaveChangesAsync(ct);
        return null;
    }

    private Task RetireAsync(MonitoredProbe probe, CancellationToken ct) =>
        retirement.RetireAsync(probe.DeviceId, "probe.", SeriesKeys.ProbeByName(probe.Name), ct);

    private static void Apply(MonitoredProbe p, ProbeRequest r)
    {
        p.DeviceId = r.DeviceId; p.Name = r.Name.Trim(); p.Type = r.Type; p.Target = r.Target.Trim(); p.Port = r.Port;
        p.Expectation = r.Expectation; p.IntervalSeconds = r.IntervalSeconds; p.TimeoutMs = r.TimeoutMs; p.Retries = r.Retries;
        p.Enabled = r.Enabled; p.LastRun = null;
    }
}
