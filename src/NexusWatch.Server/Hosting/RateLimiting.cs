using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Hosting;

public static class RateLimiting
{
    public static void AddNexusRateLimiting(this IServiceCollection services) => services.AddRateLimiter(o =>
    {
        o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        static string Ip(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "local";
        static RateLimitPartition<string> Window(string key, int perMinute) =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1) });
        static int Limit(HttpContext c, string name, int fallback) =>
            c.RequestServices.GetRequiredService<IConfiguration>().GetValue($"RateLimits:{name}", fallback);

        // The global budget is keyed by the caller's IP; many agents may share one NAT address.
        o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(c => Window(Ip(c), Limit(c, "PerIpPerMinute", 3000)));
        o.AddPolicy(AccessPolicies.LoginRateLimit, c => Window("login:" + Ip(c), Limit(c, "LoginPerMinute", 10)));
        o.AddPolicy(AccessPolicies.RegisterRateLimit, c => Window("register:" + Ip(c), Limit(c, "RegisterPerMinute", 10)));
        o.AddPolicy(AccessPolicies.AgentRateLimit, c =>
            Window("agent:" + (c.User.FindFirstValue(AgentAuthenticationHandler.AgentIdClaim) ?? Ip(c)), Limit(c, "AgentPerMinute", 240)));
    });
}
