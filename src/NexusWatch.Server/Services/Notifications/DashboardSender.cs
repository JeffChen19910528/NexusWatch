using NexusWatch.Core;

namespace NexusWatch.Server.Services;

public sealed class DashboardSender(IRealtimeNotifier realtime) : INotificationSender
{
    public ChannelType Type => ChannelType.Dashboard;
    public Task SendAsync(NotificationChannel channel, OutgoingNotification message, CancellationToken ct) =>
        realtime.NotificationAsync(message.Subject, message.Body);
}
