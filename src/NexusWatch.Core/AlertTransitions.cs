namespace NexusWatch.Core;

/// <summary>Which devices a rule applies to.</summary>
public static class AlertScope
{
    public static bool Includes(AlertRule rule, MonitoredDevice device) =>
        device.Enabled
        && (rule.DeviceId is null || rule.DeviceId == device.Id)
        && (rule.GroupId is null || rule.GroupId == device.GroupId)
        && (string.IsNullOrEmpty(rule.Environment) || string.Equals(rule.Environment, device.Environment, StringComparison.OrdinalIgnoreCase))
        && (string.IsNullOrEmpty(rule.Tag) || device.Tags.Any(t => string.Equals(t.Tag, rule.Tag, StringComparison.OrdinalIgnoreCase)));
}

/// <summary>An alert that changed and has to be published. <see cref="Notify"/> is null when nobody is to be notified.</summary>
public sealed record AlertChange(Alert Alert, NotificationKind? Notify);

/// <summary>
/// Every change of an alert's state goes through here, whether it is caused by evaluation, by a user or by
/// monitoring being removed.
/// </summary>
public static class AlertTransitions
{
    public static void Resolve(this Alert alert, DateTimeOffset at, string? by)
    {
        alert.Status = AlertStatus.Resolved;
        alert.ResolvedAt = at;
        alert.ResolvedBy = by;
    }

    public static void Acknowledge(this Alert alert, string owner)
    {
        alert.Status = AlertStatus.Acknowledged;
        alert.SuppressedUntil = null;
        alert.Owner = owner;
    }

    public static void Suppress(this Alert alert, DateTimeOffset until)
    {
        alert.Status = AlertStatus.Suppressed;
        alert.SuppressedUntil = until;
    }

    /// <summary>The state an alert returns to when it is open again: acknowledged if somebody ever acknowledged it.</summary>
    private static AlertStatus OpenStatus(Alert alert) =>
        alert.Acknowledgments.Count > 0 ? AlertStatus.Acknowledged : AlertStatus.Triggered;

    /// <summary>Carries out the decision made by <see cref="AlertLifecycle.Decide"/>.</summary>
    /// <param name="previous">Required for every action except Create and None.</param>
    /// <returns>
    /// The change to publish, or null when nothing is to be published. For <see cref="AlertAction.Create"/>
    /// the returned alert is new and the caller has to store it.
    /// </returns>
    public static AlertChange? Apply(
        AlertAction action, AlertRule rule, MonitoredDevice device, string dimensionKey, Alert? previous,
        Evaluation evaluation, DateTimeOffset now)
    {
        var quiet = device.SuppressedUntil > now || previous?.Status == AlertStatus.Suppressed;
        switch (action)
        {
            case AlertAction.Create:
                return new AlertChange(Create(rule, device, dimensionKey, evaluation, now), NotificationKind.Triggered);

            case AlertAction.Reopen:
                previous!.Status = OpenStatus(previous);
                previous.ResolvedAt = null;
                previous.ResolvedBy = null;
                previous.OccurrenceCount++;
                Update(previous, rule, device, evaluation, now);
                return new AlertChange(previous, null); // flapping inside the cooldown is recorded but not re-notified

            case AlertAction.Escalate:
                Update(previous!, rule, device, evaluation, now);
                return new AlertChange(previous!, quiet ? null : NotificationKind.Escalated);

            case AlertAction.Deescalate:
                Update(previous!, rule, device, evaluation, now);
                return new AlertChange(previous!, null);

            case AlertAction.Refresh:
                Observe(previous!, evaluation, now);
                return null;

            case AlertAction.Resolve:
                previous!.Resolve(now, "system");
                Observe(previous!, evaluation, now);
                return new AlertChange(previous!, quiet ? null : NotificationKind.Recovered);

            case AlertAction.EndSuppression:
                previous!.Status = OpenStatus(previous);
                previous.SuppressedUntil = null;
                return new AlertChange(previous, null);

            default:
                return null;
        }
    }

    private static Alert Create(AlertRule rule, MonitoredDevice device, string dimensionKey, Evaluation e, DateTimeOffset now) => new()
    {
        RuleId = rule.Id, DeviceId = device.Id, RuleName = rule.Name, Metric = rule.Metric,
        DimensionKey = dimensionKey, Severity = e.Breach!.Value, Status = AlertStatus.Triggered,
        Message = AlertLifecycle.Describe(rule, device.Name, dimensionKey, e),
        TriggerValue = e.Value, LastValue = e.Value, Threshold = e.Threshold,
        TriggeredAt = now, LastEvaluatedAt = now,
    };

    private static void Observe(Alert alert, Evaluation e, DateTimeOffset now)
    {
        alert.LastValue = e.Value;
        alert.LastEvaluatedAt = now;
    }

    private static void Update(Alert alert, AlertRule rule, MonitoredDevice device, Evaluation e, DateTimeOffset now)
    {
        alert.Severity = e.Breach!.Value;
        alert.Threshold = e.Threshold;
        alert.Message = AlertLifecycle.Describe(rule, device.Name, alert.DimensionKey, e);
        Observe(alert, e, now);
    }
}
