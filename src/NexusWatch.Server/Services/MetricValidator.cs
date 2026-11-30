using System.Text.RegularExpressions;
using NexusWatch.Contracts;

namespace NexusWatch.Server.Services;

public static partial class MetricValidator
{
    [GeneratedRegex("^[a-z][a-z0-9_]*(\\.[a-z0-9_]+)+$")]
    private static partial Regex NamePattern();

    /// <summary>Metrics only the server may produce, so an agent cannot forge availability signals.</summary>
    private static bool IsServerOwned(string metric) =>
        metric == M.DeviceUp || metric.StartsWith("probe.", StringComparison.Ordinal) || metric.StartsWith("snmp.", StringComparison.Ordinal);

    /// <returns>Null when valid, otherwise the rejection reason.</returns>
    public static string? Validate(MetricSampleDto s, DateTimeOffset now, TimeSpan maxAge)
    {
        if (s.Metric is null || s.Metric.Length > 100 || !NamePattern().IsMatch(s.Metric)) return "invalid metric name";
        if (IsServerOwned(s.Metric)) return $"{s.Metric}: reserved for the server";
        if (!double.IsFinite(s.Value)) return $"{s.Metric}: value is not finite";
        if (s.Value < 0) return $"{s.Metric}: negative value";
        if (string.IsNullOrEmpty(s.Unit) || s.Unit.Length > 32) return $"{s.Metric}: missing unit";
        if (MetricCatalog.Units.TryGetValue(s.Metric, out var unit) && unit != s.Unit)
            return $"{s.Metric}: unit '{s.Unit}' does not match '{unit}'";
        if (s.Unit == MetricUnits.Percent && s.Value > 100.5) return $"{s.Metric}: percentage above 100";
        if (s.Unit == MetricUnits.Boolean && s.Value is not (0 or 1)) return $"{s.Metric}: boolean must be 0 or 1";
        if (s.Timestamp > now.AddMinutes(5)) return $"{s.Metric}: timestamp is in the future (check the agent clock)";
        if (s.Timestamp < now - maxAge) return $"{s.Metric}: older than raw retention";
        if (s.Dimensions is { } d)
        {
            if (d.Count > ProtocolLimits.MaxDimensions) return $"{s.Metric}: too many dimensions";
            if (d.Any(kv => kv.Key.Length is 0 or > 64 || kv.Value is null || kv.Value.Length > ProtocolLimits.MaxDimensionLength
                            || kv.Key.Contains('\0') || kv.Value.Contains('\0')))
                return $"{s.Metric}: invalid dimension";
        }
        return null;
    }
}
