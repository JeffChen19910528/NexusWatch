using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Data;

public static class Seeder
{
    /// <summary>Idempotent reference data. Existing rules, channels and settings are never overwritten.</summary>
    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var db = services.GetRequiredService<NexusDbContext>();
        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
        var firstRun = !await db.Permissions.AnyAsync(ct);

        foreach (var (name, description) in Perm.Descriptions)
            if (!await db.Permissions.AnyAsync(p => p.Name == name, ct))
                db.Permissions.Add(new Permission { Name = name, Description = description });
        await db.SaveChangesAsync(ct);

        foreach (var roleName in Roles.All)
        {
            var role = await roles.FindByNameAsync(roleName);
            if (role is null)
            {
                role = new IdentityRole(roleName);
                var result = await roles.CreateAsync(role);
                if (!result.Succeeded) throw new InvalidOperationException($"Could not create role {roleName}.");
            }
            foreach (var permission in Perm.ForRole(roleName))
                if (!await db.RolePermissions.AnyAsync(r => r.RoleId == role.Id && r.PermissionName == permission, ct))
                    db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionName = permission });
        }

        var known = await db.MetricDefinitions.Select(d => d.Name).ToListAsync(ct);
        db.MetricDefinitions.AddRange(MetricCatalog.Units.Where(u => !known.Contains(u.Key))
            .Select(u => new MetricDefinition { Name = u.Key, Unit = u.Value }));

        // Only on first run, so that rules an administrator deleted do not come back.
        if (firstRun)
        {
            db.AlertRules.AddRange(DefaultAlertRules.Create());
            db.NotificationChannels.Add(new NotificationChannel
            {
                Name = "Dashboard", Type = ChannelType.Dashboard, MinimumSeverity = Severity.Warning, MaxPerHour = 500,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Creates the first administrator only while no user exists. There is no default password.</summary>
    public static async Task<bool> BootstrapAdminAsync(IServiceProvider services, string email, string password, ILogger logger)
    {
        var users = services.GetRequiredService<UserManager<AppUser>>();
        if (await users.Users.AnyAsync()) return false;
        var user = new AppUser { UserName = email, Email = email, DisplayName = "Administrator", LockoutEnabled = true };
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
            throw new InvalidOperationException("Could not create the first administrator: " + string.Join(" ", created.Errors.Select(e => e.Description)));
        await users.AddToRoleAsync(user, Roles.Administrator);
        var db = services.GetRequiredService<NexusDbContext>();
        db.AuditLogs.Add(new AuditLog { At = DateTimeOffset.UtcNow, Actor = "bootstrap", Action = "user.create_first_admin", TargetType = "user", TargetId = user.Id });
        await db.SaveChangesAsync();
        logger.LogInformation("First administrator created. Remove the bootstrap password from configuration now.");
        return true;
    }
}
