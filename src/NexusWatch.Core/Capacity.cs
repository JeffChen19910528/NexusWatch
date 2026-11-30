namespace NexusWatch.Core;

public enum ForecastConfidence { InsufficientData, Low, Medium, High }

public sealed record CapacityForecast(
    ForecastConfidence Confidence, double? GrowthPerDay, double? DaysUntilExhaustion, double? RSquared,
    double SpanDays, int PointCount, string Explanation);

public sealed record UsageStatistics(int PointCount, double Average, double P95, double Peak, DateTimeOffset? PeakAt, double PercentOfTimeAbove);

public static class CapacityPlanner
{
    public const int MinimumPoints = 48;
    public const double MinimumSpanDays = 3;
    private const double MaximumHorizonDays = 3650;

    /// <summary>Least-squares trend over historical usage. It is an extrapolation, not a prediction.</summary>
    public static CapacityForecast Forecast(IReadOnlyList<Observation> used, double capacity)
    {
        var span = used.Count < 2 ? 0 : (used.Max(p => p.Timestamp) - used.Min(p => p.Timestamp)).TotalDays;
        if (used.Count < MinimumPoints || span < MinimumSpanDays || capacity <= 0)
            return new CapacityForecast(ForecastConfidence.InsufficientData, null, null, null, span, used.Count,
                $"Needs at least {MinimumPoints} hourly points spanning {MinimumSpanDays} days; has {used.Count} points over {span:0.0} days.");

        var origin = used.Min(p => p.Timestamp);
        var xs = used.Select(p => (p.Timestamp - origin).TotalDays).ToArray();
        var meanX = xs.Average();
        var meanY = used.Average(p => p.Value);
        double sxx = 0, sxy = 0, syy = 0;
        for (var i = 0; i < xs.Length; i++)
        {
            var dx = xs[i] - meanX;
            var dy = used[i].Value - meanY;
            sxx += dx * dx;
            sxy += dx * dy;
            syy += dy * dy;
        }
        var slope = sxy / sxx;
        var r2 = syy <= 0 ? 1 : sxy * sxy / (sxx * syy);
        var latest = used.OrderBy(p => p.Timestamp).Last().Value;

        // Growth under 0.01% of capacity per day is indistinguishable from flat.
        if (slope <= capacity * 0.0001)
            return new CapacityForecast(ForecastConfidence.Low, slope, null, r2, span, used.Count,
                "No sustained growth in the observed period, so no exhaustion date is estimated.");

        var confidence = span >= 14 && r2 >= 0.8 ? ForecastConfidence.High
            : span >= 7 && r2 >= 0.5 ? ForecastConfidence.Medium
            : ForecastConfidence.Low;
        var days = Math.Max(0, (capacity - latest) / slope);
        if (days > MaximumHorizonDays)
            return new CapacityForecast(confidence, slope, null, r2, span, used.Count,
                "At the observed rate exhaustion is more than 10 years away.");

        return new CapacityForecast(confidence, slope, days, r2, span, used.Count,
            $"Linear extrapolation of {span:0.0} days of history (R² {r2:0.00}). Not a guarantee: workload changes invalidate it.");
    }

    public static UsageStatistics Statistics(IReadOnlyList<Observation> points, double aboveThreshold)
    {
        if (points.Count == 0) return new UsageStatistics(0, 0, 0, 0, null, 0);
        var sorted = points.Select(p => p.Value).Order().ToArray();
        var peak = points.MaxBy(p => p.Value);
        var p95 = sorted[Math.Clamp((int)Math.Ceiling(sorted.Length * 0.95) - 1, 0, sorted.Length - 1)];
        return new UsageStatistics(points.Count, sorted.Average(), p95, peak.Value, peak.Timestamp,
            100.0 * points.Count(p => p.Value >= aboveThreshold) / points.Count);
    }
}
