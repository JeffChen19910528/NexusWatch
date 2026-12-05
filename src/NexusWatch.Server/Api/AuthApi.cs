using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

public sealed record LoginRequest(string Email, string Password);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record CreateUserRequest(string Email, string? DisplayName, string Role, string Password);
public sealed record UpdateUserRequest(string? DisplayName, string Role, bool Disabled, string? NewPassword);

public sealed class CreateUserValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(200);
        RuleFor(x => x.DisplayName).MaximumLength(200);
        RuleFor(x => x.Role).Must(r => Roles.All.Contains(r)).WithMessage("Unknown role.");
        RuleFor(x => x.Password).NotEmpty().MaximumLength(200);
    }
}

public sealed class UpdateUserValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserValidator()
    {
        RuleFor(x => x.DisplayName).MaximumLength(200);
        RuleFor(x => x.Role).Must(r => Roles.All.Contains(r)).WithMessage("Unknown role.");
        RuleFor(x => x.NewPassword).MaximumLength(200);
    }
}

public static class AuthApi
{
    private const string LoginRefused = "Invalid email or password, or the account is locked.";
    private static string? _decoyHash;

    /// <summary>Performs one password verification against a hash nobody knows the password of.</summary>
    private static void SpendPasswordCheck(IPasswordHasher<AppUser> hasher, string password)
    {
        var decoy = new AppUser();
        _decoyHash ??= hasher.HashPassword(decoy, Secrets.Generate());
        hasher.VerifyHashedPassword(decoy, _decoyHash, password);
    }

    private static string Describe(IdentityResult result) => string.Join(" ", result.Errors.Select(e => e.Description));

    public static void MapAuthApi(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/v1/auth");

        auth.MapGet("/csrf", (HttpContext http, IAntiforgery antiforgery) =>
            Results.Ok(new { token = antiforgery.GetAndStoreTokens(http).RequestToken })).AllowAnonymous();

        auth.MapPost("/login", async (LoginRequest request, SignInManager<AppUser> signIn, UserManager<AppUser> users,
            IPasswordHasher<AppUser> hasher, AuditService audit) =>
        {
            if (request.Email is { Length: > 256 } || request.Password is { Length: > 200 })
                return Results.Problem(LoginRefused, statusCode: 401);
            var user = await users.FindByEmailAsync(request.Email ?? "");
            // An unknown or locked account must cost as much as a wrong password, or timing reveals which accounts exist.
            if (user is null || await users.IsLockedOutAsync(user)) SpendPasswordCheck(hasher, request.Password ?? "");
            var result = user is null
                ? Microsoft.AspNetCore.Identity.SignInResult.Failed
                : await signIn.PasswordSignInAsync(user, request.Password ?? "", isPersistent: false, lockoutOnFailure: true);
            await audit.WriteAsync("auth.login", "user", user?.Id,
                result.Succeeded ? null : result.IsLockedOut ? "locked out" : "invalid credentials",
                result.Succeeded, request.Email is { Length: <= 200 } e ? e : "unknown");
            // One message for every failure so that accounts cannot be enumerated.
            return result.Succeeded ? Results.NoContent() : Results.Problem(LoginRefused, statusCode: 401);
        }).AllowAnonymous().RequireRateLimiting(AccessPolicies.LoginRateLimit);

        auth.MapPost("/logout", async (ClaimsPrincipal principal, SignInManager<AppUser> signIn, HubSessions sessions, AuditService audit) =>
        {
            await audit.WriteAsync("auth.logout", "user");
            await signIn.SignOutAsync();
            sessions.Disconnect(principal.FindFirstValue(ClaimTypes.NameIdentifier));
            return Results.NoContent();
        }).RequireAuthorization();

        auth.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new
        {
            email = user.Identity!.Name,
            roles = user.FindAll(ClaimTypes.Role).Select(c => c.Value),
            permissions = user.FindAll(Perm.ClaimType).Select(c => c.Value),
        })).RequireAuthorization(Perm.Read);

        auth.MapPost("/change-password", async (ChangePasswordRequest request, ClaimsPrincipal principal,
            UserManager<AppUser> users, SignInManager<AppUser> signIn, HubSessions sessions, AuditService audit) =>
        {
            var user = await users.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();
            var result = await users.ChangePasswordAsync(user, request.CurrentPassword ?? "", request.NewPassword ?? "");
            await audit.WriteAsync("auth.change_password", "user", user.Id, success: result.Succeeded);
            if (!result.Succeeded) return EndpointExtensions.Invalid(Describe(result));
            await signIn.RefreshSignInAsync(user);
            sessions.Disconnect(user.Id);
            return Results.NoContent();
        }).RequireAuthorization(Perm.Read).RequireRateLimiting(AccessPolicies.LoginRateLimit);

        var admin = app.MapGroup("/api/v1/users").RequireAuthorization(Perm.UsersManage);

        admin.MapGet("/", async (NexusDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var now = clock.GetUtcNow();
            var users = await db.Users.AsNoTracking().OrderBy(u => u.Email).ToListAsync(ct);
            var roles = (await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id select new { ur.UserId, r.Name })
                .ToListAsync(ct)).ToLookup(x => x.UserId, x => x.Name);
            return Results.Ok(users.Select(u => new
            {
                u.Id, u.Email, u.DisplayName, role = roles[u.Id].FirstOrDefault(),
                disabled = u.LockoutEnd is { } end && end > now.AddYears(50),
                lockedUntil = u.LockoutEnd > now ? u.LockoutEnd : null,
            }));
        });

        admin.MapPost("/", async (CreateUserRequest request, UserManager<AppUser> users, AuditService audit) =>
        {
            var user = new AppUser { UserName = request.Email, Email = request.Email, DisplayName = request.DisplayName, LockoutEnabled = true };
            var created = await users.CreateAsync(user, request.Password);
            if (!created.Succeeded) return EndpointExtensions.Invalid(Describe(created));
            await users.AddToRoleAsync(user, request.Role);
            await audit.WriteAsync("user.create", "user", user.Id, $"{request.Email} as {request.Role}");
            return Results.Created($"/api/v1/users/{user.Id}", new { user.Id });
        }).Validate<CreateUserRequest>();

        admin.MapPut("/{id}", async (string id, UpdateUserRequest request, UserManager<AppUser> users, NexusDbContext db,
            HubSessions sessions, AuditService audit) =>
        {
            // All or nothing: returning before the commit rolls every earlier step back.
            await using var transaction = await db.Database.BeginTransactionAsync();
            var user = await users.FindByIdAsync(id);
            if (user is null) return Results.NotFound();
            var current = await users.GetRolesAsync(user);
            if (current.Contains(Roles.Administrator) && (request.Role != Roles.Administrator || request.Disabled))
            {
                var activeAdmins = (await users.GetUsersInRoleAsync(Roles.Administrator))
                    .Count(u => u.LockoutEnd is null || u.LockoutEnd < DateTimeOffset.UtcNow.AddYears(50));
                if (activeAdmins <= 1) return EndpointExtensions.Conflict("The last active administrator cannot be demoted or disabled.");
            }
            user.DisplayName = request.DisplayName;
            user.LockoutEnabled = true;
            user.LockoutEnd = request.Disabled ? DateTimeOffset.MaxValue : null;
            var updated = await users.UpdateAsync(user);
            if (!updated.Succeeded) return EndpointExtensions.Invalid(Describe(updated));
            if (!current.SequenceEqual([request.Role]))
            {
                await users.RemoveFromRolesAsync(user, current);
                await users.AddToRoleAsync(user, request.Role);
            }
            if (!string.IsNullOrEmpty(request.NewPassword))
            {
                var token = await users.GeneratePasswordResetTokenAsync(user);
                var reset = await users.ResetPasswordAsync(user, token, request.NewPassword);
                if (!reset.Succeeded) return EndpointExtensions.Invalid(Describe(reset));
            }
            // Invalidates existing sessions so role and status changes take effect.
            await users.UpdateSecurityStampAsync(user);
            await audit.WriteAsync("user.update", "user", user.Id,
                $"role={request.Role} disabled={request.Disabled} credentialReset={!string.IsNullOrEmpty(request.NewPassword)}");
            await transaction.CommitAsync();
            sessions.Disconnect(user.Id);
            return Results.NoContent();
        }).Validate<UpdateUserRequest>();
    }
}
