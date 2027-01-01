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

        /// <summary>Latest values, loaded once per metric however many rules watch it.</summary>
        public Dictionary<string, List<LatestMetric>> SeriesByMetric { get; } = new(StringComparer.Ordinal);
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

        var series = (await LoadSeriesAsync(rule, cycle, ct))
            .Where(s => cycle.Devices.TryGetValue(s.DeviceId, out var d) && AlertScope.Includes(rule, d)).ToList();
        var history = await LoadHistoryAsync(rule, series, cycle, ct);

        foreach (var item in series)
        {
            var device = cycle.Devices[item.DeviceId];
            // A series that needed no history is decided by its latest value alone.
            var observations = history.GetValueOrDefault((item.DeviceId, item.DimensionKey))
                               ?? [new Observation(item.Timestamp, item.Value)];
            var evaluation = evaluator.Evaluate(rule, observations, cycle.Now, cycle.StaleAfter);
            previousAlerts.TryGetValue((item.DeviceId, item.DimensionKey), out var previous);
            var action = AlertLifecycle.Decide(rule, previous, evaluation, cycle.Now, device.SuppressedUntil > cycle.Now);

            var change = AlertTransitions.Apply(action, rule, device, item.DimensionKey, previous, evaluation, cycle.Now);
            if (change is null) continue;
            if (action == AlertAction.Create) db.Alerts.Add(change.Alert);
            changes.Add(change);
        }

        await notifications.EnqueueAsync(changes, cycle.Settings, ct);
        await db.SaveChangesAsync(ct);
        // Otherwise every later save would compare everything tracked so far, once per rule.
        db.ChangeTracker.Clear();

        foreach (var change in changes) await realtime.AlertChangedAsync(change.Alert);
    }

    private async Task<IEnumerable<LatestMetric>> LoadSeriesAsync(AlertRule rule, Cycle cycle, CancellationToken ct)
    {
        if (!cycle.SeriesByMetric.TryGetValue(rule.Metric, out var series))
            cycle.SeriesByMetric[rule.Metric] = series =
                await db.LatestMetrics.AsNoTracking().Where(l => l.Metric == rule.Metric).ToListAsync(ct);
        return string.IsNullOrEmpty(rule.DimensionFilter)
            ? series
            : series.Where(s => s.DimensionKey.Contains(rule.DimensionFilter, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The alert that matters for each series: the open one, otherwise the newest still inside the cooldown.</summary>
    private async Task<Dictionary<(Guid, string), Alert>> LoadPreviousAlertsAsync(AlertRule rule, DateTimeOffset now, CancellationToken ct) =>
        (await db.Alerts.Include(a => a.Acknowledgments)
            .Where(a => a.RuleId == rule.Id && (a.Status != AlertStatus.Resolved || a.ResolvedAt >= now.AddSeconds(-rule.CooldownSeconds)))
            .ToListAsync(ct))
        .GroupBy(a => (a.DeviceId, a.DimensionKey))
        .ToDictionary(g => g.Key, g => g.OrderBy(a => a.Status == AlertStatus.Resolved).ThenByDescending(a => a.TriggeredAt).First());

    private sealed record Point(Guid DeviceId, string DimensionKey, DateTimeOffset Timestamp, double Value);

    /// <summary>
    /// The history of every series of a rule that needs it, in one query. The number of round trips depends on
    /// the number of rules only, and healthy series cost nothing beyond their latest value.
    /// </summary>
    private async Task<Dictionary<(Guid, string), List<Observation>>> LoadHistoryAsync(
        AlertRule rule, List<LatestMetric> series, Cycle cycle, CancellationToken ct)
    {
        var wanted = series
            .Where(s => evaluator.NeedsHistory(rule, new Observation(s.Timestamp, s.Value), cycle.Now, cycle.StaleAfter)).ToList();
        if (wanted.Count == 0) return [];

        var devices = wanted.Select(s => s.DeviceId).ToArray();
        var keys = wanted.Select(s => s.DimensionKey).ToArray();
        // Twice the window tolerates collection intervals that do not divide it evenly.
        var from = wanted.Select(s => s.Timestamp.AddSeconds(-2 * rule.ForSeconds - 60)).ToArray();
        var to = wanted.Select(s => s.Timestamp).ToArray();

        // LATERAL with OFFSET 0 makes the database seek the primary key once per series.
        var points = await db.Database.SqlQuery<Point>(
            $"""
            SELECT x.d AS "DeviceId", x.k AS "DimensionKey", p."Timestamp", p."Value"
            FROM unnest({devices}, {keys}, {from}, {to}) AS x(d, k, f, t)
            CROSS JOIN LATERAL (
              SELECT s."Timestamp", s."Value" FROM "MetricSamples" s
              WHERE s."DeviceId" = x.d AND s."Metric" = {rule.Metric} AND s."DimensionKey" = x.k
                AND s."Timestamp" >= x.f AND s."Timestamp" <= x.t
              OFFSET 0) AS p
            """).ToListAsync(ct);

        // A series that needed history but has none stored stays empty: nothing is known about its duration.
        var result = wanted.ToDictionary(s => (s.DeviceId, s.DimensionKey), _ => new List<Observation>());
        foreach (var p in points.OrderBy(p => p.Timestamp))
            result[(p.DeviceId, p.DimensionKey)].Add(new Observation(p.Timestamp, p.Value));
        return result;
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
        db.ChangeTracker.Clear();
        foreach (var alert in orphaned) await realtime.AlertChangedAsync(alert);
    }
}
