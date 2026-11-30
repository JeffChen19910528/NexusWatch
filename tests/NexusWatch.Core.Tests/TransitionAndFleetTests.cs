using NexusWatch.Contracts;
using NexusWatch.Core;

namespace NexusWatch.Core.Tests;

public class AlertTransitionTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly AlertRule Rule = new() { Name = "CPU", Metric = M.CpuUsage, WarningThreshold = 80, CriticalThreshold = 95 };
    private static readonly Evaluation Critical = new(true, Severity.Critical, 97, 95);
    private static readonly Evaluation Healthy = new(true, null, 10, 80);

    private static MonitoredDevice Device(DateTimeOffset? suppressedUntil = null) => new() { Name = "srv", SuppressedUntil = suppressedUntil };

    private static Alert Open(Severity severity = Severity.Warning) => new() { Severity = severity, Status = AlertStatus.Triggered, OccurrenceCount = 1 };

    private static AlertChange? Apply(AlertAction action, Alert? previous, Evaluation evaluation, MonitoredDevice? device = null) =>
        AlertTransitions.Apply(action, Rule, device ?? Device(), "", previous, evaluation, Now);

    [Fact]
    public void Creating_notifies_and_records_the_trigger_value()
    {
        var change = Apply(AlertAction.Create, null, Critical)!;
        Assert.Equal(NotificationKind.Triggered, change.Notify);
        Assert.Equal((AlertStatus.Triggered, Severity.Critical, 97d, 95d), (change.Alert.Status, change.Alert.Severity, change.Alert.TriggerValue, change.Alert.Threshold));
    }

    [Fact]
    public void Resolving_notifies_recovery_unless_the_device_or_alert_is_suppressed()
    {
        var change = Apply(AlertAction.Resolve, Open(), Healthy)!;
        Assert.Equal(NotificationKind.Recovered, change.Notify);
        Assert.Equal((AlertStatus.Resolved, "system", 10d), (change.Alert.Status, change.Alert.ResolvedBy, change.Alert.LastValue));

        Assert.Null(Apply(AlertAction.Resolve, Open(), Healthy, Device(Now.AddHours(1)))!.Notify);
        var suppressed = Open();
        suppressed.Suppress(Now.AddHours(1));
        Assert.Null(Apply(AlertAction.Resolve, suppressed, Healthy)!.Notify);
    }

    [Fact]
    public void Reopening_keeps_the_acknowledgement_and_does_not_notify_again()
    {
        var alert = Open();
        alert.Acknowledgments.Add(new AlertAcknowledgment { User = "a" });
        alert.Resolve(Now.AddMinutes(-1), "system");

        var change = Apply(AlertAction.Reopen, alert, Critical)!;

        Assert.Null(change.Notify);
        Assert.Equal((AlertStatus.Acknowledged, 2, (DateTimeOffset?)null), (alert.Status, alert.OccurrenceCount, alert.ResolvedAt));
    }

    [Fact]
    public void Only_escalation_notifies_a_severity_change()
    {
        Assert.Equal(NotificationKind.Escalated, Apply(AlertAction.Escalate, Open(), Critical)!.Notify);
        Assert.Null(Apply(AlertAction.Deescalate, Open(Severity.Critical), new Evaluation(true, Severity.Warning, 85, 80))!.Notify);
    }

    [Fact]
    public void Refreshing_updates_the_value_without_publishing()
    {
        var alert = Open();
        Assert.Null(Apply(AlertAction.Refresh, alert, Critical));
        Assert.Equal((97d, Now, Severity.Warning), (alert.LastValue, alert.LastEvaluatedAt, alert.Severity));
        Assert.Null(Apply(AlertAction.None, alert, Healthy));
    }

    [Fact]
    public void A_rule_only_applies_to_enabled_devices_that_match_every_filter()
    {
        var device = new MonitoredDevice { Environment = "Prod", Tags = [new DeviceTag { Tag = "edge" }] };
        Assert.True(AlertScope.Includes(new AlertRule { Environment = "prod", Tag = "EDGE" }, device));
        Assert.False(AlertScope.Includes(new AlertRule { Environment = "prod", Tag = "core" }, device));
        Assert.False(AlertScope.Includes(new AlertRule { DeviceId = Guid.NewGuid() }, device));
        device.Enabled = false;
        Assert.False(AlertScope.Includes(new AlertRule(), device));
    }
}

public class FleetMetricsTests
{
    private static readonly DateTimeOffset At = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();

    private static LatestMetric Of(Guid device, string metric, double value, string key = "") =>
        new() { DeviceId = device, Metric = metric, Value = value, DimensionKey = key, Timestamp = At };

    [Fact]
    public void Cpu_is_weighted_by_cores_and_missing_weights_count_as_one()
    {
        var weighted = new FleetMetrics([Of(A, M.CpuUsage, 100), Of(B, M.CpuUsage, 0), Of(A, M.CpuCores, 3)]);
        Assert.Equal(75, weighted.WeightedAverage(M.CpuUsage, M.CpuCores)!.Value);
    }

    [Fact]
    public void A_percentage_ignores_series_that_lack_a_total()
    {
        var fleet = new FleetMetrics(
        [
            Of(A, M.DiskUsed, 50, "disk=C:"), Of(A, M.DiskTotal, 100, "disk=C:"), Of(B, M.DiskUsed, 999, "disk=D:"),
        ]);
        Assert.Equal(50, fleet.Percentage(M.DiskUsed, M.DiskTotal)!.Value);
    }

    [Fact]
    public void No_data_gives_no_figure_instead_of_zero()
    {
        var empty = new FleetMetrics([]);
        Assert.Null(empty.Sum(M.NetRxBps));
        Assert.Null(empty.Percentage(M.MemUsed, M.MemTotal));
    }

    [Fact]
    public void A_dimension_fragment_matches_whole_values_only()
    {
        Assert.True(DimensionKey.Includes("probe=web|type=Http", "probe=web"));
        Assert.False(DimensionKey.Includes("probe=web2|type=Http", "probe=web"));
    }
}
