using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

/// <summary>
/// The open real-time connections of each user. A WebSocket is authenticated only once, so it has to be cut
/// when the account behind it changes.
/// </summary>
public sealed class HubSessions
{
    private readonly ConcurrentDictionary<string, (string UserId, HubCallerContext Context)> _connections = new();

    public void Add(string userId, HubCallerContext context) => _connections[context.ConnectionId] = (userId, context);

    public void Remove(string connectionId) => _connections.TryRemove(connectionId, out _);

    public void Disconnect(string? userId)
    {
        if (userId is null) return;
        foreach (var (_, session) in _connections)
            if (session.UserId == userId) session.Context.Abort();
    }
}

[Authorize(Policy = Perm.Read)]
public sealed class MonitoringHub(HubSessions sessions, SignInManager<AppUser> signIn) : Hub
{
    public const string Path = "/hubs/monitoring";

    public override async Task OnConnectedAsync()
    {
        // The cookie is revalidated only periodically; a disabled account must not reconnect in the meantime.
        if (Context.User is null || await signIn.ValidateSecurityStampAsync(Context.User) is not { } user)
        {
            Context.Abort();
            return;
        }
        sessions.Add(user.Id, Context);
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        sessions.Remove(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    public Task WatchDevice(Guid deviceId) => Groups.AddToGroupAsync(Context.ConnectionId, Group(deviceId));
    public Task UnwatchDevice(Guid deviceId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(deviceId));
    public static string Group(Guid deviceId) => $"device:{deviceId}";
}

public sealed record LiveSample(string Metric, string DimensionKey, double Value, DateTimeOffset Timestamp);

/// <summary>Push updates. Delivery is best effort: the database stays the source of truth.</summary>
public interface IRealtimeNotifier
{
    Task MetricsAsync(Guid deviceId, IReadOnlyList<LiveSample> samples);
    Task DeviceChangedAsync(MonitoredDevice device);
    Task AlertChangedAsync(Alert alert);
    Task NotificationAsync(string subject, string body);
}

public sealed class SignalRNotifier(IHubContext<MonitoringHub> hub, ILogger<SignalRNotifier> logger) : IRealtimeNotifier
{
    private static readonly TimeSpan BroadcastInterval = TimeSpan.FromSeconds(1);
    private int _broadcastPending;

    public Task MetricsAsync(Guid deviceId, IReadOnlyList<LiveSample> samples)
    {
        ScheduleBroadcast();
        return Safe(() => hub.Clients.Group(MonitoringHub.Group(deviceId)).SendAsync("deviceMetrics", new { deviceId, samples }));
    }

    /// <summary>
    /// Tells every browser that data changed at most once per interval. Sending it for every batch would cost
    /// batches x browsers messages for a hint the browser throttles anyway.
    /// </summary>
    private void ScheduleBroadcast()
    {
        if (Interlocked.Exchange(ref _broadcastPending, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(BroadcastInterval);
            Interlocked.Exchange(ref _broadcastPending, 0);
            await Safe(() => hub.Clients.All.SendAsync("metricsUpdated", new { at = DateTimeOffset.UtcNow }));
        });
    }

    public Task DeviceChangedAsync(MonitoredDevice device)
    {
        var payload = new { deviceId = device.Id, status = device.Status.ToString(), health = device.Health.ToString() };
        return Safe(() => hub.Clients.All.SendAsync("deviceChanged", payload));
    }

    public Task AlertChangedAsync(Alert alert)
    {
        var payload = new
        {
            alertId = alert.Id, deviceId = alert.DeviceId, severity = alert.Severity.ToString(),
            status = alert.Status.ToString(), message = alert.Message,
        };
        return Safe(() => hub.Clients.All.SendAsync("alertChanged", payload));
    }

    public Task NotificationAsync(string subject, string body) =>
        Safe(() => hub.Clients.All.SendAsync("notification", new { subject, body }));

    private async Task Safe(Func<Task> send)
    {
        try { await send(); }
        catch (Exception ex) { logger.LogWarning(ex, "Real-time delivery failed"); }
    }
}
