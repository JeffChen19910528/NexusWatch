using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.HttpOverrides;
using NexusWatch.Contracts;
using NexusWatch.Server.Api;

namespace NexusWatch.Server.Hosting;

/// <summary>The middleware pipeline. The order is part of the security design.</summary>
public static class RequestPipeline
{
    public static void UseNexusPipeline(this WebApplication app)
    {
        var requireHttps = app.Configuration.RequiresHttps(app.Environment);
        app.UseTrustedProxyHeaders();
        app.UseExceptionHandler();
        if (requireHttps) app.UseHttpsOnly();
        app.UseSecurityHeaders();

        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.UseRouting();
        app.UseCors();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        app.UseCsrfProtection();
    }

    private static void UseTrustedProxyHeaders(this WebApplication app)
    {
        var config = app.Configuration;
        if (!config.GetValue("Security:TrustForwardedHeaders", false)) return;
        // Only loopback proxies are trusted by default (nginx or IIS on the same host).
        var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
        foreach (var proxy in config.GetSection("Security:KnownProxies").Get<string[]>() ?? [])
            forwarded.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
        app.UseForwardedHeaders(forwarded);
    }

    private static void UseHttpsOnly(this WebApplication app)
    {
        app.UseHsts();
        // Redirecting would let a client send a credential over HTTP first, so API calls over HTTP are refused.
        app.Use(async (context, next) =>
        {
            if (!context.Request.IsHttps && !context.Request.Path.StartsWithSegments("/health"))
            {
                if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/hubs"))
                {
                    context.Response.StatusCode = 400;
                    await context.Response.WriteAsync("HTTPS is required.");
                    return;
                }
                context.Response.Redirect($"https://{context.Request.Host.Host}{context.Request.Path}{context.Request.QueryString}", permanent: false);
                return;
            }
            await next();
        });
    }

    private static void UseSecurityHeaders(this WebApplication app) => app.Use(async (context, next) =>
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        // 'unsafe-inline' styles are required by the UI component library's runtime styling; scripts stay same-origin.
        headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self' ws: wss:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
        if (context.Request.Path.StartsWithSegments("/api")) headers.CacheControl = "no-store";
        await next();
    });

    /// <summary>CSRF protection for cookie-authenticated, state-changing requests. Agent calls use a header credential instead.</summary>
    private static void UseCsrfProtection(this WebApplication app) => app.Use(async (context, next) =>
    {
        var request = context.Request;
        var unsafeMethod = !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method));
        var agentCall = request.Headers.Authorization.ToString().StartsWith(AgentAuth.Scheme + " ", StringComparison.Ordinal)
                        || request.Path.Equals(AgentsApi.RegisterPath, StringComparison.OrdinalIgnoreCase);
        if (unsafeMethod && !agentCall && request.Path.StartsWithSegments("/api"))
        {
            try { await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context); }
            catch (AntiforgeryValidationException)
            {
                await Results.Problem("Missing or invalid CSRF token.", statusCode: 400).ExecuteAsync(context);
                return;
            }
        }
        await next();
    });
}
