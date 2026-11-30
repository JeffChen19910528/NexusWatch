using FluentValidation;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

public sealed class ProbeValidator : AbstractValidator<ProbeRequest>
{
    public ProbeValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Target).NotEmpty().MaximumLength(500);
        // One host per check: CIDR blocks, ranges and lists are rejected so a probe cannot become a scan.
        RuleFor(x => x.Target).Must(HostRules.IsSingleHost)
            .When(x => x.Type != ProbeType.Http).WithMessage("The target must be a single host name or IP address.");
        RuleFor(x => x.Target).Must(t => Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.UserInfo == "")
            .When(x => x.Type == ProbeType.Http).WithMessage("An http(s) URL without embedded credentials is required.");
        RuleFor(x => x.Port).NotNull().When(x => x.Type == ProbeType.Tcp);
        RuleFor(x => x.Port).InclusiveBetween(1, 65535).When(x => x.Port is not null);
        RuleFor(x => x.Expectation).NotEmpty().When(x => x.Type == ProbeType.Dns).WithMessage("DNS checks need a record name to resolve.");
        RuleFor(x => x.Expectation).MaximumLength(255);
        RuleFor(x => x.IntervalSeconds).InclusiveBetween(10, 86400);
        RuleFor(x => x.TimeoutMs).InclusiveBetween(100, 30000);
        RuleFor(x => x.Retries).InclusiveBetween(0, 5);
    }
}

public static class ProbesApi
{
    private const string Url = "/api/v1/network/probes";

    public static void MapProbesApi(this IEndpointRouteBuilder app)
    {
        var network = app.MapGroup("/api/v1/network").RequireAuthorization(Perm.Read);

        network.MapGet("/probes", async (NexusDbContext db, AvailabilityQuery availability, CancellationToken ct,
            Guid? deviceId, ProbeType? type, int? page, int? pageSize) =>
        {
            var query = db.Probes.AsNoTracking().Include(p => p.Device).AsQueryable();
            if (deviceId is not null) query = query.Where(p => p.DeviceId == deviceId);
            if (type is not null) query = query.Where(p => p.Type == type);
            var result = await query.OrderBy(p => p.Name).ThenBy(p => p.Id).ToPagedAsync(page, pageSize, ct);
            var recent = await availability.Last24HoursAsync(M.ProbeUp, result.Items.Select(p => p.DeviceId).Distinct().ToArray(), ct);
            return Results.Ok(result.Map(p => Shape(p, recent)));
        });

        network.MapPost("/probes", async (ProbeRequest r, ProbeConfigurationService probes, CancellationToken ct) =>
                (await probes.CreateAsync(r, ct)).Created(Url))
            .RequireAuthorization(Perm.ProbesManage).Validate<ProbeRequest>();

        network.MapPut("/probes/{id:guid}", async (Guid id, ProbeRequest r, ProbeConfigurationService probes, CancellationToken ct) =>
                (await probes.UpdateAsync(id, r, ct)).NoContent())
            .RequireAuthorization(Perm.ProbesManage).Validate<ProbeRequest>();

        network.MapDelete("/probes/{id:guid}", async (Guid id, ProbeConfigurationService probes, CancellationToken ct) =>
                (await probes.DeleteAsync(id, ct)).NoContent())
            .RequireAuthorization(Perm.ProbesManage);

        network.MapPost("/probes/{id:guid}/run", async (Guid id, NexusDbContext db, AgentlessMonitor monitor, AuditService audit, CancellationToken ct) =>
        {
            if (!await db.Probes.AnyAsync(p => p.Id == id, ct)) return Results.NotFound();
            await monitor.RunAsync(AgentlessCheckKind.Probe, id, ct);
            await audit.WriteAsync("probe.run", "probe", id);
            var probe = await db.Probes.AsNoTracking().FirstAsync(p => p.Id == id, ct);
            return Results.Ok(new { probe.LastUp, probe.LastResponseMs, probe.LastPacketLossPercent, probe.LastMessage, probe.LastRun });
        }).RequireAuthorization(Perm.ProbesManage);
    }

    private static object Shape(MonitoredProbe p, Dictionary<(Guid, string), double> availability)
    {
        var key = SeriesKeys.Probe(p);
        return new
        {
            p.Id, p.DeviceId, deviceName = p.Device!.Name, p.Name, p.Type, p.Target, p.Port, p.Expectation, p.IntervalSeconds,
            p.TimeoutMs, p.Retries, p.Enabled, p.LastRun, p.LastUp, p.LastResponseMs, p.LastPacketLossPercent, p.LastMessage,
            p.LastSuccess, dimensionKey = key,
            availability24h = availability.TryGetValue((p.DeviceId, key), out var a) ? a : (double?)null,
        };
    }
}
