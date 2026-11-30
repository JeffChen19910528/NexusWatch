using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using NexusWatch.Core;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

[Authorize(Policy = Perm.Read)]
public sealed class MonitoringHub : Hub
{
    public const string Path = "/hubs/monitoring";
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
    public Task MetricsAsync(Guid deviceId, IReadOnlyList<LiveSample> samples) => Safe(async () =>
    {
        await hub.Clients.All.SendAsync("metricsUpdated", new { deviceId, at = samples.Max(s => s.Timestamp) });
        await hub.Clients.Group(MonitoringHub.Group(deviceId)).SendAsync("deviceMetrics", new { deviceId, samples });
    });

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
