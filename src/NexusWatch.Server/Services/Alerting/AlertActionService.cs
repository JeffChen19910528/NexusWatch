using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>What a user can do to an open alert, including the follow-up that every change needs.</summary>
public sealed class AlertActionService(
    NexusDbContext db, DeviceHealthService health, IRealtimeNotifier realtime, AuditService audit, TimeProvider clock)
{
    public Task<ServiceError?> AcknowledgeAsync(Guid id, string user, string? owner, string? note, CancellationToken ct) =>
        ChangeAsync(id, ct, alert =>
        {
            if (note?.Length > 2000 || owner?.Length > 200) return ServiceError.Invalid("Note or owner is too long.");
            alert.Acknowledge(string.IsNullOrWhiteSpace(owner) ? user : owner);
            db.AlertAcknowledgments.Add(new AlertAcknowledgment { AlertId = id, User = user, Note = note, At = clock.GetUtcNow() });
            audit.Add("alert.acknowledge", "alert", id, $"owner={alert.Owner}");
            return null;
        });

    public Task<ServiceError?> ResolveAsync(Guid id, string? user, CancellationToken ct) =>
        ChangeAsync(id, ct, alert =>
        {
            alert.Resolve(clock.GetUtcNow(), user);
            audit.Add("alert.resolve", "alert", id);
            return null;
        });

    public Task<ServiceError?> SuppressAsync(Guid id, int minutes, CancellationToken ct) =>
        ChangeAsync(id, ct, alert =>
        {
            if (minutes is < 1 or > 43200) return ServiceError.Invalid("Minutes must be between 1 and 43200.");
            alert.Suppress(clock.GetUtcNow().AddMinutes(minutes));
            audit.Add("alert.suppress", "alert", id, $"minutes={minutes}");
            return null;
        });

    private async Task<ServiceError?> ChangeAsync(Guid id, CancellationToken ct, Func<Alert, ServiceError?> mutate)
    {
        var alert = await db.Alerts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (alert is null) return ServiceError.NotFound;
        if (alert.Status == AlertStatus.Resolved) return ServiceError.Conflict("The alert is already resolved.");
        if (mutate(alert) is { } failure) return failure;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return ServiceError.Conflict("The alert changed while you were editing it. Reload and retry."); }
        await health.UpdateAsync(ct);
        await realtime.AlertChangedAsync(alert);
        return null;
    }
}
