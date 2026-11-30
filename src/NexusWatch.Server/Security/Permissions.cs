using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Security;

public static class Roles
{
    public const string Administrator = "Administrator";
    public const string Operator = "Operator";
    public const string Viewer = "Viewer";
    public static readonly string[] All = [Administrator, Operator, Viewer];
}

public static class Perm
{
    public const string ClaimType = "permission";
    public const string Read = "monitoring.read";
    public const string DevicesWrite = "devices.write";
    public const string AlertsManage = "alerts.manage";
    public const string RulesManage = "rules.manage";
    public const string ProbesManage = "probes.manage";
    public const string AgentsManage = "agents.manage";
    public const string SettingsManage = "settings.manage";
    public const string UsersManage = "users.manage";
    public const string AuditRead = "audit.read";

    public static readonly Dictionary<string, string> Descriptions = new()
    {
        [Read] = "View monitoring data",
        [DevicesWrite] = "Create and change devices, groups, relationships and watched services",
        [AlertsManage] = "Acknowledge, resolve and suppress alerts",
        [RulesManage] = "Manage alert rules and notification channels",
        [ProbesManage] = "Configure agentless checks and provider connections",
        [AgentsManage] = "Enroll, rotate and revoke agents",
        [SettingsManage] = "Change system settings",
        [UsersManage] = "Manage users and roles",
        [AuditRead] = "Read audit logs",
    };

    public static IReadOnlyList<string> ForRole(string role) => role switch
    {
        Roles.Administrator => [.. Descriptions.Keys],
        Roles.Operator => [Read, DevicesWrite, AlertsManage],
        _ => [Read],
    };
}

/// <summary>Adds permission claims from the RolePermissions table to the signed-in principal.</summary>
public sealed class PermissionClaimsFactory(
    UserManager<AppUser> users, RoleManager<IdentityRole> roles, IOptions<IdentityOptions> options, NexusDbContext db)
    : UserClaimsPrincipalFactory<AppUser, IdentityRole>(users, roles, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        var permissions = await (
            from ur in db.UserRoles
            join rp in db.RolePermissions on ur.RoleId equals rp.RoleId
            where ur.UserId == user.Id
            select rp.PermissionName).Distinct().ToListAsync();
        identity.AddClaims(permissions.Select(p => new Claim(Perm.ClaimType, p)));
        return identity;
    }
}
