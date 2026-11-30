using Microsoft.EntityFrameworkCore;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

public sealed record ChannelTestResult(bool Success, string? Error);

/// <summary>Sends a test message immediately, bypassing the outbox, and audits the outcome.</summary>
public sealed class ChannelTester(NexusDbContext db, NotificationGateway gateway, AuditService audit)
{
    /// <returns>Null when the channel does not exist.</returns>
    public async Task<ChannelTestResult?> TestAsync(Guid channelId, CancellationToken ct)
    {
        var channel = await db.NotificationChannels.AsNoTracking().FirstOrDefaultAsync(c => c.Id == channelId, ct);
        if (channel is null) return null;
        string? error = null;
        try
        {
            await gateway.SendAsync(channel, new OutgoingNotification("[NexusWatch] Test notification", "This is a test notification.", []), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { error = Redactor.Redact(ex.GetBaseException().Message); }
        await audit.WriteAsync("notification_channel.test", "notification_channel", channelId, error, error is null);
        return new ChannelTestResult(error is null, error);
    }
}
