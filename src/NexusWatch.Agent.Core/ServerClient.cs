using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Core;

/// <summary>Holds the current identity; rotation swaps it atomically.</summary>
public sealed class AgentSession(ICredentialStore store)
{
    private volatile AgentIdentity? _identity = store.Load();
    public AgentIdentity? Identity => _identity;

    public void Update(AgentIdentity identity)
    {
        store.Save(identity); // persist first: the old secret stays valid until the new one is used
        _identity = identity;
    }
}

/// <summary>The calls that manage the agent itself. Metric delivery is <see cref="IMetricPublisher"/>.</summary>
public interface IAgentControlChannel
{
    Task<AgentIdentity> RegisterAsync(RegisterRequest registration, CancellationToken ct);
    Task<HeartbeatResponse> HeartbeatAsync(HeartbeatRequest heartbeat, CancellationToken ct);
    /// <summary>Obtains a new secret and makes it the current one.</summary>
    Task RotateCredentialAsync(CancellationToken ct);
}

public sealed class ServerClient(HttpClient http, AgentSession session, ILogger<ServerClient> logger)
    : IMetricPublisher, IAgentControlChannel
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private HttpRequestMessage Authorized(string path, object? body)
    {
        var identity = session.Identity ?? throw new InvalidOperationException("The agent is not registered.");
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = body is null ? null : JsonContent.Create(body, body.GetType(), options: Json),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(AgentAuth.Scheme, $"{identity.AgentId}.{identity.Secret}");
        return request;
    }

    public async Task<AgentIdentity> RegisterAsync(RegisterRequest registration, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("api/v1/agents/register", registration, Json, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"Registration failed with HTTP {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(ct)}",
                null, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<RegisterResponse>(Json, ct))!;
        return new AgentIdentity(result.AgentId, result.DeviceId, result.Secret);
    }

    public async Task<PublishOutcome> PublishAsync(MetricBatchRequest batch, CancellationToken ct)
    {
        try
        {
            using var request = Authorized("api/v1/agents/metrics", batch);
            using var response = await http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content.ReadFromJsonAsync<MetricBatchResponse>(Json, ct);
                if (result is { Rejected: > 0 })
                    logger.LogWarning("Server rejected {Count} sample(s): {Reasons}", result.Rejected, string.Join("; ", result.RejectionReasons));
                return PublishOutcome.Delivered;
            }
            logger.LogWarning("Metric upload returned HTTP {Status}", (int)response.StatusCode);
            return response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => PublishOutcome.Unauthorized,
                HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnprocessableEntity => PublishOutcome.Discard,
                _ => PublishOutcome.Retry,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("Metric upload failed: {Reason}", ex.GetBaseException().Message);
            return PublishOutcome.Retry;
        }
    }

    public async Task<HeartbeatResponse> HeartbeatAsync(HeartbeatRequest heartbeat, CancellationToken ct)
    {
        using var request = Authorized("api/v1/agents/heartbeat", heartbeat);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<HeartbeatResponse>(Json, ct))!;
    }

    public async Task RotateCredentialAsync(CancellationToken ct)
    {
        using var request = Authorized("api/v1/agents/credentials/rotate", null);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var result = (await response.Content.ReadFromJsonAsync<RotateCredentialResponse>(Json, ct))!;
        session.Update(session.Identity! with { Secret = result.Secret });
        logger.LogInformation("Agent credential rotated");
    }
}
