using FluentValidation;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

public sealed class HypervisorValidator : AbstractValidator<HypervisorRequest>
{
    public HypervisorValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Endpoint).NotEmpty().MaximumLength(500)
            .Must(e => Uri.TryCreate(e, UriKind.Absolute, out var u) && u.Scheme == "https" && u.UserInfo == "")
            .WithMessage("An https URL without embedded credentials is required.");
        RuleFor(x => x.Username).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Password).MaximumLength(256);
        RuleFor(x => x.CertificateThumbprint).Must(t => string.IsNullOrEmpty(t) || t.Replace(":", "").Trim() is { Length: 64 } h && h.All(Uri.IsHexDigit))
            .WithMessage("The thumbprint must be a SHA-256 value (64 hex characters).");
        RuleFor(x => x.IntervalSeconds).InclusiveBetween(30, 3600);
    }
}

/// <summary>Virtual machines and the hypervisors that report them.</summary>
public static class VirtualizationApi
{
    private const string HypervisorUrl = "/api/v1/hypervisors";

    public static void MapVirtualizationApi(this IEndpointRouteBuilder app)
    {
        MapVirtualMachines(app);
        MapHypervisors(app);
    }

    private static void MapVirtualMachines(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/vms", async (NexusDbContext db, CancellationToken ct, Guid? hypervisorId, string? search, int? page, int? pageSize) =>
        {
            var query = db.VirtualMachines.AsNoTracking().Include(v => v.Hypervisor).AsQueryable();
            if (hypervisorId is not null) query = query.Where(v => v.HypervisorId == hypervisorId);
            if (!string.IsNullOrWhiteSpace(search)) { var like = Paging.Like(search); query = query.Where(v => EF.Functions.ILike(v.Name, like, Paging.LikeEscape)); }
            var result = await query.OrderBy(v => v.Name).ThenBy(v => v.Id).ToPagedAsync(page, pageSize, ct);
            return Results.Ok(result.Map(Shape));
        }).RequireAuthorization(Perm.Read);

        app.MapGet("/api/v1/vms/{id:guid}", async (Guid id, NexusDbContext db, CancellationToken ct) =>
            await db.VirtualMachines.AsNoTracking().Include(v => v.Hypervisor).FirstOrDefaultAsync(v => v.Id == id, ct) is { } vm
                ? Results.Ok(Shape(vm)) : Results.NotFound()).RequireAuthorization(Perm.Read);
    }

    private static void MapHypervisors(IEndpointRouteBuilder app)
    {
        var hv = app.MapGroup(HypervisorUrl).RequireAuthorization(Perm.Read);

        hv.MapGet("/", async (NexusDbContext db, CancellationToken ct) => Results.Ok(
            await db.Hypervisors.AsNoTracking().OrderBy(h => h.Name).Select(h => new
            {
                h.Id, h.DeviceId, h.Provider, h.Name, h.Endpoint, h.Username, hasPassword = h.ProtectedPassword != null,
                h.CertificateThumbprint, h.Enabled, h.IntervalSeconds, h.Connected, h.Diagnostic, h.HostCpuUsagePercent,
                h.HostMemoryUsagePercent, h.HostLogicalCores, h.HostMemoryBytes, h.Version, h.CollectedAt,
                vmCount = db.VirtualMachines.Count(v => v.HypervisorId == h.Id),
            }).ToListAsync(ct)));

        hv.MapPost("/", async (HypervisorRequest r, HypervisorConfigurationService hypervisors, CancellationToken ct) =>
                (await hypervisors.CreateAsync(r, ct)).Created(HypervisorUrl))
            .RequireAuthorization(Perm.ProbesManage).Validate<HypervisorRequest>();

        hv.MapPut("/{id:guid}", async (Guid id, HypervisorRequest r, HypervisorConfigurationService hypervisors, CancellationToken ct) =>
                (await hypervisors.UpdateAsync(id, r, ct)).NoContent())
            .RequireAuthorization(Perm.ProbesManage).Validate<HypervisorRequest>();

        hv.MapDelete("/{id:guid}", async (Guid id, HypervisorConfigurationService hypervisors, CancellationToken ct) =>
                (await hypervisors.DeleteAsync(id, ct)).NoContent())
            .RequireAuthorization(Perm.ProbesManage);
    }

    private static object Shape(VirtualMachine v) => new
    {
        v.Id, v.HypervisorId, hypervisorName = v.Hypervisor?.Name, provider = v.Hypervisor?.Provider, deviceId = v.Hypervisor?.DeviceId,
        v.ExternalId, v.Name, v.PowerState, v.AllocatedVcpu, v.AllocatedMemoryBytes, v.CpuUsagePercent, v.CpuUsageMhz,
        v.GuestMemoryUsedBytes, v.VirtualDiskCapacityBytes, v.NetworkBytesPerSec, v.UptimeSeconds, v.CollectedAt,
        hypervisorConnected = v.Hypervisor?.Connected,
        unavailable = StorageJson.Deserialize<List<UnavailableMetricDto>>(v.UnavailableJson),
    };
}
