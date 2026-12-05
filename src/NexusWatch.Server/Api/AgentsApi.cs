using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

public sealed record EnrollmentTokenRequest(string Description, int ValidHours, Guid? DeviceId);
public sealed record AgentUpdateRequest(int? CollectionIntervalSeconds, bool ClearCertificateBinding = false);

public static class AgentsApi
{
    /// <summary>Anonymous and exempt from CSRF: the enrollment token is the credential.</summary>
    public const string RegisterPath = "/api/v1/agents/register";

    private static readonly string[] CredentialPaths =
        ["/api/v1/agents/heartbeat", "/api/v1/agents/metrics", "/api/v1/agents/credentials/rotate"];

    /// <summary>
    /// A call to an agent endpoint that carries an agent credential. The header alone is not enough: anything else
    /// is a user request and keeps the user protections (CSRF, the per-user rate budget).
    /// </summary>
    public static bool IsAgentCall(HttpRequest request) =>
        request.Headers.Authorization.ToString().StartsWith(AgentAuth.Scheme + " ", StringComparison.Ordinal)
        && CredentialPaths.Any(p => request.Path.Equals(p, StringComparison.OrdinalIgnoreCase));

    private static Guid AgentId(ClaimsPrincipal p) => Guid.Parse(p.FindFirstValue(AgentAuthenticationHandler.AgentIdClaim)!);
    private static Guid DeviceId(ClaimsPrincipal p) => Guid.Parse(p.FindFirstValue(AgentAuthenticationHandler.DeviceIdClaim)!);

    public static void MapAgentsApi(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/agents");

        group.MapPost("/register", async (RegisterRequest request, AgentEnrollmentService enrollment, HttpContext http, CancellationToken ct) =>
        {
            var certificate = await http.Connection.GetClientCertificateAsync(ct);
            var (response, error) = await enrollment.RegisterAsync(request, certificate?.GetCertHashString(HashAlgorithmName.SHA256), ct);
            return error?.ToProblem() ?? Results.Ok(response);
        }).AllowAnonymous().RequireRateLimiting(AccessPolicies.RegisterRateLimit);

        var agentOnly = group.MapGroup("").RequireAuthorization(AccessPolicies.Agent).RequireRateLimiting(AccessPolicies.AgentRateLimit);

        agentOnly.MapPost("/heartbeat", async (HeartbeatRequest request, ClaimsPrincipal principal, AgentHeartbeatService heartbeats,
            CancellationToken ct) => Results.Ok(await heartbeats.ProcessAsync(AgentId(principal), request, ct)));

        agentOnly.MapPost("/metrics", async (MetricBatchRequest request, ClaimsPrincipal principal, MetricIngestionService ingestion,
            CancellationToken ct) =>
        {
            var (response, error) = await ingestion.IngestAsync(DeviceId(principal), request, ct);
            return error?.ToProblem() ?? Results.Ok(response);
        });

        agentOnly.MapPost("/credentials/rotate", async (ClaimsPrincipal principal, AgentCredentialService credentials, CancellationToken ct) =>
        {
            var current = Guid.Parse(principal.FindFirstValue(AgentAuthenticationHandler.CredentialIdClaim)!);
            return Results.Ok(new RotateCredentialResponse(await credentials.RotateAsync(AgentId(principal), current, ct)));
        });

        var admin = group.MapGroup("").RequireAuthorization(Perm.Read);

        admin.MapGet("/", async (NexusDbContext db, CancellationToken ct, int? page, int? pageSize) =>
        {
            var result = await db.Agents.AsNoTracking().Include(a => a.Device)
                .OrderBy(a => a.RevokedAt != null).ThenBy(a => a.Device!.Name).ThenBy(a => a.Id).ToPagedAsync(page, pageSize, ct);
            return Results.Ok(result.Map(a => new
            {
                a.Id, a.DeviceId, deviceName = a.Device!.Name, deviceStatus = a.Device.Status, a.Platform, a.Version, a.RegisteredAt,
                a.LastHeartbeat, a.LastSuccessfulCollection, a.RevokedAt, a.RotationRequested, a.BufferedBatches, a.DroppedBatches,
                a.CollectionIntervalSeconds, certificateBound = a.CertificateThumbprint != null,
                collectors = a.ReadCollectors(),
            }));
        });

        var manage = group.MapGroup("").RequireAuthorization(Perm.AgentsManage);

        manage.MapPost("/enrollment-tokens", async (EnrollmentTokenRequest request, AgentEnrollmentService enrollment, HttpContext http,
            CancellationToken ct) =>
        {
            var (token, error) = await enrollment.CreateTokenAsync(
                request.Description, request.ValidHours, request.DeviceId, http.User.Identity!.Name!, ct);
            return error?.ToProblem() ?? Results.Ok(token);
        });

        manage.MapGet("/enrollment-tokens", async (NexusDbContext db, CancellationToken ct) => Results.Ok(
            await db.EnrollmentTokens.AsNoTracking().OrderByDescending(t => t.CreatedAt).Take(100)
                .Select(t => new { t.Id, t.Description, t.CreatedAt, t.ExpiresAt, t.UsedAt, t.CreatedBy }).ToListAsync(ct)));

        manage.MapDelete("/enrollment-tokens/{id:guid}", async (Guid id, NexusDbContext db, AuditService audit, CancellationToken ct) =>
        {
            var token = await db.EnrollmentTokens.FindAsync([id], ct);
            if (token is null) return Results.NotFound();
            db.EnrollmentTokens.Remove(token);
            audit.Add("agent.enrollment_token_deleted", "enrollment_token", id);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        manage.MapPut("/{id:guid}", async (Guid id, AgentUpdateRequest request, NexusDbContext db, AuditService audit, CancellationToken ct) =>
        {
            if (request.CollectionIntervalSeconds is < 5 or > 3600) return EndpointExtensions.Invalid("The interval must be 5-3600 seconds.");
            var agent = await db.Agents.FindAsync([id], ct);
            if (agent is null) return Results.NotFound();
            agent.CollectionIntervalSeconds = request.CollectionIntervalSeconds;
            if (request.ClearCertificateBinding) agent.CertificateThumbprint = null;
            audit.Add("agent.update", "agent", id, $"interval={request.CollectionIntervalSeconds} clearCertificate={request.ClearCertificateBinding}");
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        manage.MapPost("/{id:guid}/rotate", async (Guid id, NexusDbContext db, AuditService audit, CancellationToken ct) =>
        {
            var agent = await db.Agents.FindAsync([id], ct);
            if (agent is null || agent.RevokedAt is not null) return Results.NotFound();
            agent.RotationRequested = true;
            audit.Add("agent.rotation_requested", "agent", id);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        manage.MapPost("/{id:guid}/revoke", async (Guid id, AgentCredentialService credentials, CancellationToken ct) =>
            (await credentials.RevokeAgentAsync(id, ct)).NoContent());
    }
}
