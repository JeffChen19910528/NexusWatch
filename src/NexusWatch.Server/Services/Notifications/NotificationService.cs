using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

/// <summary>Outbox: alert changes enqueue rows; the dispatcher groups, rate limits and retries them.</summary>
public sealed class NotificationService(
    NexusDbContext db, NotificationGateway gateway, TimeProvider clock, ILogger<NotificationService> logger) : IAlertNotificationQueue
{
    private const int MaxAttempts = 5;
    private const int MaxGroupSize = 50;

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

    public async Task DispatchAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var dueChannels = await db.NotificationHistory
            .Where(n => n.Status == NotificationStatus.Pending && n.NextAttemptAt <= now)
            .Select(n => n.ChannelId).Distinct().ToListAsync(ct);

        foreach (var channelId in dueChannels)
        {
            var channel = await db.NotificationChannels.FirstAsync(c => c.Id == channelId, ct);
            var hourAgo = now.AddHours(-1);
            var sentThisHour = await db.NotificationHistory
                .Where(n => n.ChannelId == channelId && n.SentAt > hourAgo).Select(n => n.SentAt).Distinct().CountAsync(ct);

            // Everything waiting for the channel, including items still inside their grouping window, goes in one message.
            var pending = await db.NotificationHistory
                .Where(n => n.ChannelId == channelId && n.Status == NotificationStatus.Pending && (n.Attempts == 0 || n.NextAttemptAt <= now))
                .OrderBy(n => n.CreatedAt).Take(MaxGroupSize).ToListAsync(ct);

            if (sentThisHour >= channel.MaxPerHour)
            {
                foreach (var item in pending)
                {
                    item.NextAttemptAt = now.AddMinutes(5);
                    item.Error = $"Deferred: channel limit of {channel.MaxPerHour} messages per hour reached.";
                }
                await db.SaveChangesAsync(ct);
                continue;
            }

            var message = pending.Count == 1
                ? new OutgoingNotification(pending[0].Subject, pending[0].Body, pending)
                : new OutgoingNotification($"[NexusWatch] {pending.Count} alert notifications",
                    string.Join("\n\n", pending.Select(p => $"{p.Subject}\n{p.Body}")), pending);
            try
            {
                if (!channel.Enabled) throw new InvalidOperationException("Channel is disabled.");
                await gateway.SendAsync(channel, message, ct);
                foreach (var item in pending)
                {
                    item.Status = NotificationStatus.Sent;
                    item.SentAt = now;
                    item.Attempts++;
                    item.Error = null;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Notification via channel {Channel} failed: {Reason}", channel.Name, Redactor.Redact(ex.Message));
                foreach (var item in pending)
                {
                    item.Attempts++;
                    item.Error = Redactor.Redact(ex.GetBaseException().Message);
                    if (item.Attempts >= MaxAttempts) item.Status = NotificationStatus.Failed;
                    else item.NextAttemptAt = now.AddSeconds(30 * Math.Pow(2, item.Attempts - 1));
                }
            }
            await db.SaveChangesAsync(ct);
        }
    }
}
