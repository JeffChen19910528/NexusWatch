using NexusWatch.Core;

namespace NexusWatch.Server.Services;

public sealed record OutgoingNotification(string Subject, string Body, IReadOnlyList<NotificationHistory> Items);

/// <summary>Delivers a message over one kind of channel. Register an implementation to add a channel type.</summary>
public interface INotificationSender
{
    ChannelType Type { get; }
    Task SendAsync(NotificationChannel channel, OutgoingNotification message, CancellationToken ct);
}

/// <summary>What alert evaluation needs from notifications: queueing, never delivery.</summary>
public interface IAlertNotificationQueue
{
    /// <summary>Adds to the current unit of work; the caller's SaveChanges commits it with the alert change.</summary>
    Task EnqueueAsync(Alert alert, NotificationKind kind, PlatformSettings settings, CancellationToken ct);
}

/// <summary>The single place that picks the sender for a channel.</summary>
public sealed class NotificationGateway(IEnumerable<INotificationSender> senders)
{
    public Task SendAsync(NotificationChannel channel, OutgoingNotification message, CancellationToken ct) =>
        senders.First(s => s.Type == channel.Type).SendAsync(channel, message, ct);
}
