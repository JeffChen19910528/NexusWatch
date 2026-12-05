using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using NexusWatch.Server.Api;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Hosting;

public static class RateLimiting
{
    /// <summary>
    /// One budget per credential. The limiter runs before the agent is authenticated, so the key is the presented
    /// header itself (hashed). A wrong secret therefore cannot use up a real agent's budget, and made-up headers
    /// remain bounded by the per-address budget above.
    /// </summary>
    private static string AgentPartition(HttpContext c) =>
        AgentsApi.IsAgentCall(c.Request)
            ? "agent:" + Secrets.Hash(c.Request.Headers.Authorization.ToString())
            : "agent-ip:" + (c.Connection.RemoteIpAddress?.ToString() ?? "local");

    public static void AddNexusRateLimiting(this IServiceCollection services) => services.AddRateLimiter(o =>
    {
        o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        static string Ip(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "local";
        static RateLimitPartition<string> Window(string key, int perMinute) =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1) });
        static int Limit(HttpContext c, string name, int fallback) =>
            c.RequestServices.GetRequiredService<IConfiguration>().GetValue($"RateLimits:{name}", fallback);

        // The global budget is keyed by the caller's IP. Many agents may share one NAT address, so agent calls have
        // their own, larger budget (30000 per minute carries about 7000 agents at the default interval).
        o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(c => AgentsApi.IsAgentCall(c.Request)
            ? Window("agents-at:" + Ip(c), Limit(c, "AgentPerIpPerMinute", 30000))
            : Window(Ip(c), Limit(c, "PerIpPerMinute", 3000)));
        o.AddPolicy(AccessPolicies.LoginRateLimit, c => Window("login:" + Ip(c), Limit(c, "LoginPerMinute", 10)));
        o.AddPolicy(AccessPolicies.RegisterRateLimit, c => Window("register:" + Ip(c), Limit(c, "RegisterPerMinute", 10)));
        o.AddPolicy(AccessPolicies.AgentRateLimit, c =>
            Window(AgentPartition(c), Limit(c, "AgentPerMinute", 240)));
    });
}
