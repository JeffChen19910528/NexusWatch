using NexusWatch.Contracts;
using NexusWatch.Core;

namespace NexusWatch.Core.Tests;

public class AlertingTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Stale = TimeSpan.FromMinutes(5);
    private readonly ThresholdAlertEvaluator _evaluator = new();

    private static AlertRule Cpu(int forSeconds = 0, int cooldown = 300) =>
        new() { Name = "CPU", Metric = M.CpuUsage, WarningThreshold = 80, CriticalThreshold = 95, ForSeconds = forSeconds, CooldownSeconds = cooldown };

    private static List<Observation> Series(params (int SecondsAgo, double Value)[] points) =>
        points.Select(p => new Observation(Now.AddSeconds(-p.SecondsAgo), p.Value)).ToList();

    [Theory]
    [InlineData(79.9, null)]
    [InlineData(80, Severity.Warning)]
    [InlineData(94.9, Severity.Warning)]
    [InlineData(95, Severity.Critical)]
    public void Selects_the_highest_breached_level(double value, Severity? expected)
    {
        var result = _evaluator.Evaluate(Cpu(), Series((0, value)), Now, Stale);
        Assert.True(result.HasData);
        Assert.Equal(expected, result.Breach);
    }

    [Fact]
    public void Missing_or_stale_data_is_reported_as_no_data()
    {
        Assert.False(_evaluator.Evaluate(Cpu(), [], Now, Stale).HasData);
        Assert.False(_evaluator.Evaluate(Cpu(), Series((301, 99)), Now, Stale).HasData);
    }

    [Fact]
    public void A_breach_must_last_for_the_configured_duration()
    {
        var shortBurst = _evaluator.Evaluate(Cpu(forSeconds: 120), Series((150, 20), (60, 90), (0, 91)), Now, Stale);
        Assert.False(shortBurst.HasData);

        var sustained = _evaluator.Evaluate(Cpu(forSeconds: 120), Series((150, 85), (120, 90), (60, 90), (0, 91)), Now, Stale);
        Assert.Equal(Severity.Warning, sustained.Breach);
    }

    [Fact]
    public void A_briefly_critical_value_reports_the_level_that_has_been_sustained()
    {
        var result = _evaluator.Evaluate(Cpu(forSeconds: 120), Series((130, 85), (60, 86), (0, 99)), Now, Stale);
        Assert.Equal(Severity.Warning, result.Breach);
    }

    [Fact]
    public void Down_rules_use_a_less_than_comparison()
    {
        var rule = DefaultAlertRules.Create().Single(r => r.Metric == M.IisPoolUp);
        Assert.Equal(Severity.Critical, _evaluator.Evaluate(rule, Series((0, 0)), Now, Stale).Breach);
        Assert.Null(_evaluator.Evaluate(rule, Series((0, 1)), Now, Stale).Breach);
    }

    [Fact]
    public void Default_thresholds_match_the_specification()
    {
        var rules = DefaultAlertRules.Create().ToDictionary(r => r.Metric);
        Assert.Equal((80d, 95d), (rules[M.CpuUsage].WarningThreshold!.Value, rules[M.CpuUsage].CriticalThreshold!.Value));
        Assert.Equal((80d, 95d), (rules[M.MemUsage].WarningThreshold!.Value, rules[M.MemUsage].CriticalThreshold!.Value));
        Assert.Equal((80d, 90d), (rules[M.DiskUsage].WarningThreshold!.Value, rules[M.DiskUsage].CriticalThreshold!.Value));
        Assert.Equal((2d, 10d), (rules[M.ProbePacketLoss].WarningThreshold!.Value, rules[M.ProbePacketLoss].CriticalThreshold!.Value));
        Assert.False(rules[M.IisLog5xx].Enabled);
    }

    private static Alert Open(Severity severity = Severity.Warning, AlertStatus status = AlertStatus.Triggered) =>
        new() { Severity = severity, Status = status };

    private static Evaluation Breach(Severity? severity) => new(true, severity, 90, 80);

    [Fact]
    public void Lifecycle_creates_once_then_only_refreshes()
    {
        Assert.Equal(AlertAction.Create, AlertLifecycle.Decide(Cpu(), null, Breach(Severity.Warning), Now, false));
        Assert.Equal(AlertAction.Refresh, AlertLifecycle.Decide(Cpu(), Open(), Breach(Severity.Warning), Now, false));
    }

    [Fact]
    public void Lifecycle_escalates_deescalates_and_resolves()
    {
        Assert.Equal(AlertAction.Escalate, AlertLifecycle.Decide(Cpu(), Open(), Breach(Severity.Critical), Now, false));
        Assert.Equal(AlertAction.Deescalate, AlertLifecycle.Decide(Cpu(), Open(Severity.Critical), Breach(Severity.Warning), Now, false));
        Assert.Equal(AlertAction.Resolve, AlertLifecycle.Decide(Cpu(), Open(), Breach(null), Now, false));
    }

    [Fact]
    public void Missing_data_never_resolves_an_alert()
    {
        var noData = new Evaluation(false, null, 0, 0);
        Assert.Equal(AlertAction.None, AlertLifecycle.Decide(Cpu(), Open(), noData, Now, false));
    }

    [Fact]
    public void Retrigger_inside_the_cooldown_reopens_instead_of_creating()
    {
        var resolved = Open(status: AlertStatus.Resolved);
        resolved.ResolvedAt = Now.AddSeconds(-100);
        Assert.Equal(AlertAction.Reopen, AlertLifecycle.Decide(Cpu(cooldown: 300), resolved, Breach(Severity.Warning), Now, false));
        Assert.Equal(AlertAction.Create, AlertLifecycle.Decide(Cpu(cooldown: 60), resolved, Breach(Severity.Warning), Now, false));
    }

    [Fact]
    public void Suppression_blocks_new_alerts_and_expires()
    {
        Assert.Equal(AlertAction.None, AlertLifecycle.Decide(Cpu(), null, Breach(Severity.Critical), Now, deviceSuppressed: true));
        var suppressed = Open(status: AlertStatus.Suppressed);
        suppressed.SuppressedUntil = Now.AddMinutes(-1);
        Assert.Equal(AlertAction.EndSuppression, AlertLifecycle.Decide(Cpu(), suppressed, Breach(Severity.Warning), Now, false));
    }

    [Theory]
    [InlineData(DeviceStatus.Offline, HealthStatus.Offline)]
    [InlineData(DeviceStatus.Unknown, HealthStatus.Unknown)]
    [InlineData(DeviceStatus.Online, HealthStatus.Critical)]
    public void Health_reflects_status_before_alerts(DeviceStatus status, HealthStatus expected) =>
        Assert.Equal(expected, HealthCalculator.Calculate(status, [Severity.Warning, Severity.Critical]));

    [Fact]
    public void Information_alerts_do_not_degrade_health() =>
        Assert.Equal(HealthStatus.Healthy, HealthCalculator.Calculate(DeviceStatus.Online, [Severity.Information]));
}

public class CapacityTests
{
    private static List<Observation> Linear(int hours, double start, double perHour) =>
        Enumerable.Range(0, hours).Select(h => new Observation(DateTimeOffset.UnixEpoch.AddHours(h), start + perHour * h)).ToList();

    [Fact]
    public void Too_little_history_gives_no_estimate()
    {
        var result = CapacityPlanner.Forecast(Linear(47, 10, 1), 1000);
        Assert.Equal(ForecastConfidence.InsufficientData, result.Confidence);
        Assert.Null(result.DaysUntilExhaustion);
    }

    [Fact]
    public void Steady_growth_over_two_weeks_is_estimated_with_high_confidence()
    {
        var result = CapacityPlanner.Forecast(Linear(24 * 15, 100, 1), 1000);
        Assert.Equal(ForecastConfidence.High, result.Confidence);
        Assert.Equal(24, result.GrowthPerDay!.Value, 3);
        Assert.Equal((1000 - (100 + 24 * 15 - 1)) / 24.0, result.DaysUntilExhaustion!.Value, 3);
        Assert.Contains("Not a guarantee", result.Explanation);
    }

    [Fact]
    public void Short_history_is_only_low_confidence() =>
        Assert.Equal(ForecastConfidence.Low, CapacityPlanner.Forecast(Linear(24 * 4, 100, 1), 1000).Confidence);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Flat_or_shrinking_usage_has_no_exhaustion_date(double slope) =>
        Assert.Null(CapacityPlanner.Forecast(Linear(24 * 15, 600, slope), 1000).DaysUntilExhaustion);

    [Fact]
    public void Statistics_report_peak_percentile_and_pressure()
    {
        var stats = CapacityPlanner.Statistics(Linear(100, 1, 1), 80);
        Assert.Equal(95, stats.P95);
        Assert.Equal(100, stats.Peak);
        Assert.Equal(21, stats.PercentOfTimeAbove);
    }
}

public class ContractTests
{
    [Fact]
    public void Dimension_keys_are_order_independent_and_round_trip()
    {
        var a = DimensionKey.Create(new Dictionary<string, string> { ["b"] = "2", ["a"] = @"x|y=z\w" });
        var b = DimensionKey.Create(new Dictionary<string, string> { ["a"] = @"x|y=z\w", ["b"] = "2" });
        Assert.Equal(a, b);
        var parsed = DimensionKey.Parse(a);
        Assert.Equal(@"x|y=z\w", parsed["a"]);
        Assert.Equal("2", parsed["b"]);
        Assert.Equal("", DimensionKey.Create(null));
    }

    [Theory]
    [InlineData(M.CpuUsage, MetricUnits.Percent)]
    [InlineData(M.DiskReadBps, MetricUnits.BytesPerSec)]
    [InlineData(M.NetSpeed, MetricUnits.BitsPerSec)]
    [InlineData(M.MemTotal, MetricUnits.Bytes)]
    [InlineData(M.ProbeResponse, MetricUnits.Milliseconds)]
    [InlineData(M.NetRxPackets, MetricUnits.PerSec)]
    [InlineData(M.SnmpIfUp, MetricUnits.Boolean)]
    [InlineData(M.VmUp, MetricUnits.Boolean)]
    [InlineData(M.NetRxErrors, MetricUnits.Count)]
    public void Every_metric_has_a_consistent_unit(string metric, string unit) => Assert.Equal(unit, MetricCatalog.Units[metric]);
}
