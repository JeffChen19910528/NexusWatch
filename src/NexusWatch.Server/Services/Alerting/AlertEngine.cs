using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>
/// Loads what an evaluation needs, stores the outcome and publishes changes. The rules themselves are in Core:
/// <see cref="IAlertEvaluator"/>, <see cref="AlertLifecycle"/>, <see cref="AlertTransitions"/> and <see cref="AlertScope"/>.
/// </summary>
public sealed class AlertEngine(
    NexusDbContext db, IAlertEvaluator evaluator, IAlertNotificationQueue notifications, IRealtimeNotifier realtime,
    DeviceHealthService health, SettingsService settingsService, TimeProvider clock, ILogger<AlertEngine> logger)
{
    private sealed record Cycle(
        IReadOnlyDictionary<Guid, MonitoredDevice> Devices, DateTimeOffset Now, PlatformSettings Settings)
    {
        public TimeSpan StaleAfter => TimeSpan.FromSeconds(Settings.StaleDataSeconds);
    }

    public async Task EvaluateAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var settings = await settingsService.GetAsync(ct);
        var rules = await db.AlertRules.AsNoTracking().ToListAsync(ct);
        var devices = await db.Devices.AsNoTracking().Include(d => d.Tags).ToDictionaryAsync(d => d.Id, ct);
        var cycle = new Cycle(devices, now, settings);

        await CloseOrphanedAsync(rules, cycle, ct);

        foreach (var rule in rules.Where(r => r.Enabled))
        {
            try
            {
                await EvaluateRuleAsync(rule, cycle, ct);
            }
            catch (DbUpdateException ex)
            {
                // A concurrent user action on the same alert: drop this cycle's change and re-evaluate next time.
                logger.LogInformation(ex, "Alert evaluation for rule {Rule} will be retried", rule.Name);
                db.ChangeTracker.Clear();
            }
        }

        await health.UpdateAsync(ct);
    }

    private async Task EvaluateRuleAsync(AlertRule rule, Cycle cycle, CancellationToken ct)
    {
        var previousAlerts = await LoadPreviousAlertsAsync(rule, cycle.Now, ct);
        var changes = new List<AlertChange>();

        foreach (var item in await LoadSeriesAsync(rule, ct))
        {
            if (!cycle.Devices.TryGetValue(item.DeviceId, out var device) || !AlertScope.Includes(rule, device)) continue;

            var observations = await LoadObservationsAsync(rule, item, cycle, ct);
            var evaluation = evaluator.Evaluate(rule, observations, cycle.Now, cycle.StaleAfter);
            previousAlerts.TryGetValue((item.DeviceId, item.DimensionKey), out var previous);
            var action = AlertLifecycle.Decide(rule, previous, evaluation, cycle.Now, device.SuppressedUntil > cycle.Now);

            var change = AlertTransitions.Apply(action, rule, device, item.DimensionKey, previous, evaluation, cycle.Now);
            if (change is null) continue;
            if (action == AlertAction.Create) db.Alerts.Add(change.Alert);
            changes.Add(change);
        }

        foreach (var change in changes)
            if (change.Notify is { } kind) await notifications.EnqueueAsync(change.Alert, kind, cycle.Settings, ct);

        await db.SaveChangesAsync(ct);

        foreach (var change in changes) await realtime.AlertChangedAsync(change.Alert);
    }

    private async Task<List<LatestMetric>> LoadSeriesAsync(AlertRule rule, CancellationToken ct)
    {
        var series = await db.LatestMetrics.AsNoTracking().Where(l => l.Metric == rule.Metric).ToListAsync(ct);
        if (!string.IsNullOrEmpty(rule.DimensionFilter))
            series = series.Where(s => s.DimensionKey.Contains(rule.DimensionFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        return series;
    }

    /// <summary>The alert that matters for each series: the open one, otherwise the newest still inside the cooldown.</summary>
    private async Task<Dictionary<(Guid, string), Alert>> LoadPreviousAlertsAsync(AlertRule rule, DateTimeOffset now, CancellationToken ct) =>
        (await db.Alerts.Include(a => a.Acknowledgments)
            .Where(a => a.RuleId == rule.Id && (a.Status != AlertStatus.Resolved || a.ResolvedAt >= now.AddSeconds(-rule.CooldownSeconds)))
            .ToListAsync(ct))
        .GroupBy(a => (a.DeviceId, a.DimensionKey))
        .ToDictionary(g => g.Key, g => g.OrderBy(a => a.Status == AlertStatus.Resolved).ThenByDescending(a => a.TriggeredAt).First());

    private async Task<List<Observation>> LoadObservationsAsync(AlertRule rule, LatestMetric item, Cycle cycle, CancellationToken ct)
    {
        if (rule.ForSeconds <= 0 || cycle.Now - item.Timestamp > cycle.StaleAfter)
            return [new Observation(item.Timestamp, item.Value)];

        // Twice the window tolerates collection intervals that do not divide it evenly.
        var from = item.Timestamp.AddSeconds(-2 * rule.ForSeconds - 60);
        return await db.MetricSamples.AsNoTracking()
            .Where(s => s.DeviceId == item.DeviceId && s.Metric == item.Metric && s.DimensionKey == item.DimensionKey
                        && s.Timestamp >= from && s.Timestamp <= item.Timestamp)
            .OrderBy(s => s.Timestamp)
            .Select(s => new Observation(s.Timestamp, s.Value))
            .ToListAsync(ct);
    }

    /// <summary>Alerts whose rule or device was disabled, removed or re-scoped can no longer be evaluated.</summary>
    private async Task CloseOrphanedAsync(List<AlertRule> rules, Cycle cycle, CancellationToken ct)
    {
        var byId = rules.ToDictionary(r => r.Id);
        var open = await db.Alerts.Where(a => a.Status != AlertStatus.Resolved).ToListAsync(ct);
        var orphaned = open.Where(a => !byId.TryGetValue(a.RuleId, out var rule) || !rule.Enabled || rule.Metric != a.Metric
                                       || !cycle.Devices.TryGetValue(a.DeviceId, out var device) || !AlertScope.Includes(rule, device)).ToList();
        if (orphaned.Count == 0) return;
        foreach (var alert in orphaned) alert.Resolve(cycle.Now, "system (rule or device no longer monitored)");
        await db.SaveChangesAsync(ct);
        foreach (var alert in orphaned) await realtime.AlertChangedAsync(alert);
    }
}
