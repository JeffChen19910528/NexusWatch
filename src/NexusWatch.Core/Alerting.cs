using System.Globalization;
using NexusWatch.Contracts;

namespace NexusWatch.Core;

public readonly record struct Observation(DateTimeOffset Timestamp, double Value);

/// <param name="HasData">False when the series is missing or stale. Missing data never resolves an alert.</param>
public sealed record Evaluation(bool HasData, Severity? Breach, double Value, double Threshold);

public interface IAlertEvaluator
{
    Evaluation Evaluate(AlertRule rule, IReadOnlyList<Observation> ascending, DateTimeOffset now, TimeSpan staleAfter);

    /// <summary>False when the latest observation alone decides the outcome, so no history has to be loaded.</summary>
    bool NeedsHistory(AlertRule rule, Observation latest, DateTimeOffset now, TimeSpan staleAfter);
}

public sealed class ThresholdAlertEvaluator : IAlertEvaluator
{
    public Evaluation Evaluate(AlertRule rule, IReadOnlyList<Observation> ascending, DateTimeOffset now, TimeSpan staleAfter)
    {
        if (ascending.Count == 0) return new Evaluation(false, null, 0, 0);
        var latest = ascending[^1];
        if (now - latest.Timestamp > staleAfter) return new Evaluation(false, null, latest.Value, 0);

        var levels = new (Severity Severity, double? Threshold)[]
        {
            (Severity.Critical, rule.CriticalThreshold),
            (Severity.Warning, rule.WarningThreshold),
            (Severity.Information, rule.InformationThreshold),
        };

        var pendingBreach = false;
        double pendingThreshold = 0;
        foreach (var (severity, threshold) in levels)
        {
            if (threshold is null || !Matches(rule.Operator, latest.Value, threshold.Value)) continue;
            if (Sustained(rule, ascending, threshold.Value))
                return new Evaluation(true, severity, latest.Value, threshold.Value);
            pendingBreach = true;
            pendingThreshold = threshold.Value;
        }

        // Breaching but not yet for long enough: report "no data" so an existing alert is neither resolved nor changed.
        return pendingBreach
            ? new Evaluation(false, null, latest.Value, pendingThreshold)
            : new Evaluation(true, null, latest.Value, rule.WarningThreshold ?? rule.CriticalThreshold ?? rule.InformationThreshold ?? 0);
    }

    /// <summary>Only a fresh value that breaches a rule with a duration depends on what came before it.</summary>
    public bool NeedsHistory(AlertRule rule, Observation latest, DateTimeOffset now, TimeSpan staleAfter) =>
        rule.ForSeconds > 0 && now - latest.Timestamp <= staleAfter
        && new[] { rule.CriticalThreshold, rule.WarningThreshold, rule.InformationThreshold }
            .Any(t => t is { } threshold && Matches(rule.Operator, latest.Value, threshold));

    private static bool Sustained(AlertRule rule, IReadOnlyList<Observation> ascending, double threshold)
    {
        if (rule.ForSeconds <= 0) return true;
        var latest = ascending[^1].Timestamp;
        for (var i = ascending.Count - 1; i >= 0; i--)
        {
            if (!Matches(rule.Operator, ascending[i].Value, threshold)) return false;
            if (latest - ascending[i].Timestamp >= TimeSpan.FromSeconds(rule.ForSeconds)) return true;
        }
        return false;
    }

    public static bool Matches(ComparisonOperator op, double value, double threshold) => op switch
    {
        ComparisonOperator.GreaterThan => value > threshold,
        ComparisonOperator.GreaterOrEqual => value >= threshold,
        ComparisonOperator.LessThan => value < threshold,
        ComparisonOperator.LessOrEqual => value <= threshold,
        _ => false,
    };
}

public enum AlertAction { None, Refresh, Create, Reopen, Escalate, Deescalate, Resolve, EndSuppression }

public static class AlertLifecycle
{
    /// <summary>
    /// Decides the transition for one series. <paramref name="previous"/> is the newest alert for the
    /// rule/device/series, open or resolved. At most one unresolved alert exists per series (deduplication).
    /// </summary>
    public static AlertAction Decide(AlertRule rule, Alert? previous, Evaluation evaluation, DateTimeOffset now, bool deviceSuppressed)
    {
        var open = previous is not null && previous.Status != AlertStatus.Resolved;

        if (open && previous!.Status == AlertStatus.Suppressed && previous.SuppressedUntil is { } until && until <= now)
            return AlertAction.EndSuppression;

        if (!evaluation.HasData) return AlertAction.None;

        if (evaluation.Breach is null) return open ? AlertAction.Resolve : AlertAction.None;

        if (!open)
        {
            if (deviceSuppressed) return AlertAction.None;
            var flapping = previous?.ResolvedAt is { } resolved && now - resolved < TimeSpan.FromSeconds(rule.CooldownSeconds);
            return flapping ? AlertAction.Reopen : AlertAction.Create;
        }

        if (evaluation.Breach > previous!.Severity) return AlertAction.Escalate;
        if (evaluation.Breach < previous.Severity) return AlertAction.Deescalate;
        return AlertAction.Refresh;
    }

    public static string Describe(AlertRule rule, string deviceName, string dimensionKey, Evaluation e)
    {
        var dims = DimensionKey.Parse(dimensionKey);
        var scope = dims.Count == 0 ? "" : $" [{string.Join(", ", dims.Values)}]";
        var unit = MetricCatalog.Units.GetValueOrDefault(rule.Metric, MetricUnits.Count);
        if (unit == MetricUnits.Boolean)
            return $"{rule.Name}: {deviceName}{scope} is down";
        var symbol = rule.Operator switch
        {
            ComparisonOperator.GreaterThan => ">",
            ComparisonOperator.GreaterOrEqual => ">=",
            ComparisonOperator.LessThan => "<",
            _ => "<=",
        };
        return string.Create(CultureInfo.InvariantCulture,
            $"{rule.Name}: {deviceName}{scope} value {e.Value:0.##} {symbol} {e.Threshold:0.##} ({unit})");
    }
}

public static class DefaultAlertRules
{
    public static IEnumerable<AlertRule> Create()
    {
        yield return Pct("CPU utilization", M.CpuUsage, 80, 95, 120);
        yield return Pct("Memory utilization", M.MemUsage, 80, 95, 120);
        yield return Pct("Disk utilization", M.DiskUsage, 80, 90, 0);
        yield return Pct("Packet loss", M.ProbePacketLoss, 2, 10, 0);
        yield return Down("IIS website unavailable", M.IisSiteUp);
        yield return Down("IIS application pool stopped", M.IisPoolUp);
        yield return Down("Watched service not running", M.ServiceUp);
        yield return Down("Endpoint check failed", M.ProbeUp);
        yield return Down("Device offline", M.DeviceUp);
        yield return Down("SNMP device unreachable", M.SnmpUp);
        yield return Down("Hypervisor unreachable", M.HypervisorUp);
        // Thresholds depend on traffic volume, so this ships disabled for the administrator to configure.
        yield return new AlertRule
        {
            Name = "HTTP 5xx responses per interval", Metric = M.IisLog5xx, WarningThreshold = 10,
            CriticalThreshold = 100, Enabled = false,
        };
    }

    private static AlertRule Pct(string name, string metric, double warn, double crit, int forSeconds) =>
        new() { Name = name, Metric = metric, WarningThreshold = warn, CriticalThreshold = crit, ForSeconds = forSeconds };

    private static AlertRule Down(string name, string metric) =>
        new() { Name = name, Metric = metric, Operator = ComparisonOperator.LessThan, CriticalThreshold = 1 };
}

public static class HealthCalculator
{
    public static HealthStatus Calculate(DeviceStatus status, IEnumerable<Severity> openAlertSeverities)
    {
        if (status == DeviceStatus.Offline) return HealthStatus.Offline;
        if (status == DeviceStatus.Unknown) return HealthStatus.Unknown;
        var worst = openAlertSeverities.Cast<Severity?>().Max();
        return worst switch
        {
            Severity.Critical => HealthStatus.Critical,
            Severity.Warning => HealthStatus.Warning,
            _ => HealthStatus.Healthy,
        };
    }
}
