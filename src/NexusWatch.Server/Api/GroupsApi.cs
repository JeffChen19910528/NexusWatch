using FluentValidation;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

public sealed record GroupRequest(string Name, string? Description);

public sealed class GroupValidator : AbstractValidator<GroupRequest>
{
    public GroupValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Description).MaximumLength(500);
    }
}

public static class GroupsApi
{
    public static void MapGroupsApi(this IEndpointRouteBuilder app)
    {
        var groups = app.MapGroup("/api/v1/groups").RequireAuthorization(Perm.Read);
        groups.MapGet("/", async (NexusDbContext db, CancellationToken ct) => Results.Ok(await db.DeviceGroups.OrderBy(g => g.Name)
            .Select(g => new { g.Id, g.Name, g.Description, deviceCount = db.Devices.Count(d => d.GroupId == g.Id) }).ToListAsync(ct)));
        groups.MapPost("/", async (GroupRequest r, NexusDbContext db, AuditService audit, CancellationToken ct) =>
        {
            if (await db.DeviceGroups.AnyAsync(g => g.Name == r.Name, ct)) return EndpointExtensions.Conflict("A group with this name exists.");
            var item = new DeviceGroup { Name = r.Name, Description = r.Description };
            db.DeviceGroups.Add(item);
            audit.Add("group.create", "group", item.Id, item.Name);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/groups/{item.Id}", new { item.Id });
        }).RequireAuthorization(Perm.DevicesWrite).Validate<GroupRequest>();
        groups.MapDelete("/{id:guid}", async (Guid id, NexusDbContext db, AuditService audit, CancellationToken ct) =>
        {
            var item = await db.DeviceGroups.FindAsync([id], ct);
            if (item is null) return Results.NotFound();
            db.DeviceGroups.Remove(item);
            audit.Add("group.delete", "group", id, item.Name);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Perm.DevicesWrite);
    }
}
