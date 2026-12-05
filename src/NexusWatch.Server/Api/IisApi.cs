using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

public static class IisApi
{
    public static void MapIisApi(this IEndpointRouteBuilder app)
    {
        var iis = app.MapGroup("/api/v1/iis").RequireAuthorization(Perm.Read);

        iis.MapGet("/hosts", async (NexusDbContext db, CancellationToken ct) =>
        {
            var agents = await db.Agents.AsNoTracking().Include(a => a.Device).Where(a => a.RevokedAt == null && a.Platform == "windows").ToListAsync(ct);
            var snapshots = await db.DeviceSnapshots.AsNoTracking().Where(s => s.Kind == SnapshotKinds.Iis).ToDictionaryAsync(s => s.DeviceId, ct);
            return Results.Ok(agents.Select(a => new
            {
                a.DeviceId, deviceName = a.Device!.Name,
                status = snapshots.TryGetValue(a.DeviceId, out var s) ? StorageJson.Raw(s.Json) : (JsonElement?)null,
                collectedAt = snapshots.GetValueOrDefault(a.DeviceId)?.CollectedAt,
                collectors = a.ReadCollectors().Where(c => c.Collector.StartsWith("iis", StringComparison.OrdinalIgnoreCase)),
            }));
        });

        iis.MapGet("/websites", async (NexusDbContext db, CancellationToken ct, Guid? deviceId) =>
        {
            var rows = await (from w in db.IisWebsites.AsNoTracking()
                join d in db.Devices on w.DeviceId equals d.Id
                where deviceId == null || w.DeviceId == deviceId
                orderby d.Name, w.Name
                select new { w, d.Name }).ToListAsync(ct);
            return Results.Ok(rows.Select(r => new
            {
                r.w.DeviceId, deviceName = r.Name, r.w.Name, r.w.SiteId, r.w.State, r.w.ApplicationPool, r.w.CollectedAt,
                bindings = StorageJson.Deserialize<List<IisBindingDto>>(r.w.BindingsJson),
            }));
        });

        iis.MapGet("/application-pools", async (NexusDbContext db, CancellationToken ct, Guid? deviceId) =>
        {
            var rows = await (from p in db.IisApplicationPools.AsNoTracking()
                join d in db.Devices on p.DeviceId equals d.Id
                where deviceId == null || p.DeviceId == deviceId
                orderby d.Name, p.Name
                select new { p, d.Name }).ToListAsync(ct);
            return Results.Ok(rows.Select(r => new
            {
                r.p.DeviceId, deviceName = r.Name, r.p.Name, r.p.State, r.p.IdentityType, r.p.IdentityUser, r.p.RuntimeVersion,
                r.p.PipelineMode, r.p.CollectedAt,
                workers = StorageJson.Deserialize<List<IisWorkerDto>>(r.p.WorkersJson),
            }));
        });

        iis.MapGet("/statistics", async (IisStatisticsQuery statistics, CancellationToken ct, Guid? deviceId, DateTimeOffset? from, DateTimeOffset? to) =>
            TimeRange.IsPlausible(from) && TimeRange.IsPlausible(to)
                ? Results.Ok(await statistics.GetAsync(deviceId, from, to, ct))
                : EndpointExtensions.Invalid(TimeRange.Error));
    }
}
