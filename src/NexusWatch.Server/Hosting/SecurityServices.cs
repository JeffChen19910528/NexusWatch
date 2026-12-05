using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Hosting;

/// <summary>Authentication, authorization, cookies, CSRF, CORS and key storage.</summary>
public static class SecurityServices
{
    public static bool RequiresHttps(this IConfiguration config, IHostEnvironment environment) =>
        config.GetValue("Security:RequireHttps", !environment.IsDevelopment());

    public static void ConfigureNexusKestrel(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = ProtocolLimits.MaxRequestBytes;
            // Client certificates are optional. The agent handler enforces one only for agents bound to a certificate.
            if (config.GetValue("Security:AllowAgentCertificates", false))
                k.ConfigureHttpsDefaults(h =>
                {
                    h.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
                    h.AllowAnyClientCertificate(); // trust is established by pinning the thumbprint at enrollment
                });
        });
    }

    public static void AddNexusSecurity(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var config = builder.Configuration;
        var securePolicy = config.RequiresHttps(builder.Environment) ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;

        var keyDirectory = new DirectoryInfo(config["DataProtection:KeyDirectory"] ?? Path.Combine(builder.Environment.ContentRootPath, "keys"));
        var dataProtection = services.AddDataProtection().SetApplicationName("NexusWatch").PersistKeysToFileSystem(keyDirectory);
        if (OperatingSystem.IsWindows()) dataProtection.ProtectKeysWithDpapi(protectToLocalMachine: true);

        AddUserAccounts(services, securePolicy);
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, AgentAuthenticationHandler>(AgentAuth.Scheme, null);
        services.AddAuthorization(o =>
        {
            foreach (var permission in Perm.Descriptions.Keys)
                o.AddPolicy(permission, p => p.AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
                    .RequireAuthenticatedUser().RequireClaim(Perm.ClaimType, permission));
            o.AddPolicy(AccessPolicies.Agent, p => p.AddAuthenticationSchemes(AgentAuth.Scheme).RequireClaim(AgentAuthenticationHandler.AgentIdClaim));
        });

        services.AddAntiforgery(o =>
        {
            o.HeaderName = "X-CSRF-TOKEN";
            o.Cookie.Name = "nexuswatch.csrf";
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = securePolicy;
        });

        var origins = config.GetSection("Security:AllowedOrigins").Get<string[]>() ?? [];
        services.AddCors(o => o.AddDefaultPolicy(p =>
        {
            if (origins.Length > 0) p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
        }));
        services.AddHsts(o => o.MaxAge = TimeSpan.FromDays(180));
        services.AddSingleton<SecretProtector>();
    }

    private static void AddUserAccounts(IServiceCollection services, CookieSecurePolicy securePolicy)
    {
        services.AddIdentity<AppUser, IdentityRole>(o =>
            {
                o.Password.RequiredLength = 12;
                o.Password.RequiredUniqueChars = 5;
                o.Password.RequireNonAlphanumeric = false;
                o.User.RequireUniqueEmail = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddEntityFrameworkStores<NexusDbContext>()
            .AddDefaultTokenProviders()
            .AddClaimsPrincipalFactory<PermissionClaimsFactory>();

        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));

        services.ConfigureApplicationCookie(o =>
        {
            o.Cookie.Name = "nexuswatch.auth";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = securePolicy;
            o.ExpireTimeSpan = TimeSpan.FromHours(8);
            o.SlidingExpiration = true;
            // An API must answer with status codes, not redirects to a login page.
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
        });
    }
}
