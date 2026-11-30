using FluentValidation;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

public sealed class DeviceValidator : AbstractValidator<DeviceRequest>
{
    public DeviceValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Hostname).MaximumLength(255);
        RuleFor(x => x.IpAddresses).MaximumLength(1000);
        RuleFor(x => x.Environment).MaximumLength(64);
        RuleFor(x => x.Department).MaximumLength(128);
        RuleFor(x => x.Location).MaximumLength(128);
        RuleFor(x => x.Description).MaximumLength(1000);
        RuleFor(x => x.Tags).Must(t => t is null || (t.Count <= 20 && t.All(v => v is { Length: > 0 and <= 64 })))
            .WithMessage("At most 20 tags of 1-64 characters.");
    }
}

public static class DevicesApi
{
    private static object Shape(MonitoredDevice d) => new
    {
        d.Id, d.Name, d.Type, d.Hostname, d.IpAddresses, d.Platform, d.OsDescription, d.Environment, d.Department, d.Location,
        d.Description, d.Status, d.Health, d.LastSeen, d.CreatedAt, d.Enabled, d.SuppressedUntil, d.GroupId,
        groupName = d.Group?.Name, tags = d.Tags.Select(t => t.Tag).Order(),
    };

    public static void MapDevicesApi(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/devices").RequireAuthorization(Perm.Read);

        group.MapGet("/", async (DeviceListQuery devices, CancellationToken ct,
            string? search, DeviceStatus? status, HealthStatus? health, DeviceType? type, string? environment, Guid? groupId,
            string? tag, string? sort, bool? descending, int? page, int? pageSize) =>
        {
            var result = await devices.GetAsync(
                new DeviceListFilter(search, status, health, type, environment, groupId, tag, sort, descending == true, page, pageSize), ct);
            return Results.Ok(result.Map(r => new
            {
                device = Shape(r.Device), r.CpuPercent, r.MemoryPercent, r.MaxDiskPercent,
                r.ReceiveBytesPerSec, r.TransmitBytesPerSec, r.MetricsAt,
            }));
        });

        group.MapGet("/facets", async (NexusDbContext db, CancellationToken ct) => Results.Ok(new
        {
            environments = await db.Devices.Where(d => d.Environment != null && d.Environment != "").Select(d => d.Environment).Distinct().Order().ToListAsync(ct),
            tags = await db.DeviceTags.Select(t => t.Tag).Distinct().Order().ToListAsync(ct),
            groups = await db.DeviceGroups.OrderBy(g => g.Name).Select(g => new { g.Id, g.Name }).ToListAsync(ct),
        }));

        group.MapGet("/{id:guid}", async (Guid id, NexusDbContext db, CancellationToken ct) =>
        {
            var device = await db.Devices.AsNoTracking().Include(d => d.Tags).Include(d => d.Group).FirstOrDefaultAsync(d => d.Id == id, ct);
            if (device is null) return Results.NotFound();
            var snapshots = await db.DeviceSnapshots.AsNoTracking()
                .Where(s => s.DeviceId == id && (s.Kind == SnapshotKinds.System || s.Kind == SnapshotKinds.Disks)).ToListAsync(ct);
            var agents = await db.Agents.AsNoTracking().Where(a => a.DeviceId == id).OrderByDescending(a => a.RegisteredAt).ToListAsync(ct);
            object? Snapshot(string kind) => snapshots.FirstOrDefault(s => s.Kind == kind) is { } s
                ? new { collectedAt = s.CollectedAt, data = StorageJson.Raw(s.Json) } : null;
            return Results.Ok(new
            {
                device = Shape(device),
                system = Snapshot(SnapshotKinds.System),
                disks = Snapshot(SnapshotKinds.Disks),
                agents = agents.Select(a => new
                {
                    a.Id, a.Platform, a.Version, a.RegisteredAt, a.LastHeartbeat, a.LastSuccessfulCollection, a.RevokedAt,
                    a.BufferedBatches, a.DroppedBatches,
                    collectors = a.ReadCollectors(),
                }),
            });
        });

        group.MapGet("/{id:guid}/processes", async (Guid id, NexusDbContext db, CancellationToken ct) =>
        {
            var s = await db.DeviceSnapshots.AsNoTracking().FirstOrDefaultAsync(x => x.DeviceId == id && x.Kind == SnapshotKinds.Processes, ct);
            return Results.Ok(new
            {
                collectedAt = s?.CollectedAt,
                items = s is null ? [] : StorageJson.Deserialize<List<ProcessDto>>(s.Json)!,
            });
        });

        group.MapPost("/", async (DeviceRequest request, DeviceService devices, CancellationToken ct) =>
                (await devices.CreateAsync(request, ct)).Created("/api/v1/devices"))
            .RequireAuthorization(Perm.DevicesWrite).Validate<DeviceRequest>();

        group.MapPut("/{id:guid}", async (Guid id, DeviceRequest request, DeviceService devices, CancellationToken ct) =>
                (await devices.UpdateAsync(id, request, ct)).NoContent())
            .RequireAuthorization(Perm.DevicesWrite).Validate<DeviceRequest>();

        // Deletion removes the device's metric history, so it is limited to administrators.
        group.MapDelete("/{id:guid}", async (Guid id, NexusDbContext db, AuditService audit, CancellationToken ct) =>
        {
            var device = await db.Devices.FindAsync([id], ct);
            if (device is null) return Results.NotFound();
            db.Devices.Remove(device);
            audit.Add("device.delete", "device", id, device.Name);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Perm.AgentsManage);
    }
}
