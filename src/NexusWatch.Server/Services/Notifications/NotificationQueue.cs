using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>The write side of the outbox: alert changes become pending rows. It never delivers anything.</summary>
public sealed class NotificationQueue(NexusDbContext db, TimeProvider clock) : IAlertNotificationQueue
{
    public async Task EnqueueAsync(IReadOnlyList<AlertChange> changes, PlatformSettings settings, CancellationToken ct)
    {
        if (!changes.Any(c => c.Notify is not null)) return;
        // Read once for the whole set: an outage can change thousands of alerts in one evaluation.
        var channels = await db.NotificationChannels.AsNoTracking().Where(c => c.Enabled).ToListAsync(ct);
        foreach (var change in changes)
            if (change.Notify is { } kind) Enqueue(change.Alert, kind, channels, settings);
    }

    private void Enqueue(Alert alert, NotificationKind kind, List<NotificationChannel> channels, PlatformSettings settings)
    {
        var now = clock.GetUtcNow();
        foreach (var channel in channels)
        {
            if (alert.Severity < channel.MinimumSeverity) continue;
            if (kind == NotificationKind.Recovered && !channel.SendRecovery) continue;
            var label = kind == NotificationKind.Recovered ? "RECOVERED" : alert.Severity.ToString().ToUpperInvariant();
            db.NotificationHistory.Add(new NotificationHistory
            {
                ChannelId = channel.Id, AlertId = alert.Id, Kind = kind, Status = NotificationStatus.Pending,
                Subject = $"[{label}] {alert.Message}",
                Body = $"{kind}: {alert.Message}\nSeverity: {alert.Severity}\nTriggered: {alert.TriggeredAt:u}\nOccurrences: {alert.OccurrenceCount}",
                CreatedAt = now,
                NextAttemptAt = now.AddSeconds(settings.NotificationGroupingSeconds),
            });
        }
    }
}
