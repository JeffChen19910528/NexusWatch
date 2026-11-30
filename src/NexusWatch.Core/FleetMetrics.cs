namespace NexusWatch.Core;

/// <summary>One fleet-wide figure and how current and complete the data behind it is.</summary>
public sealed record FleetAggregate(double Value, int Devices, DateTimeOffset OldestSampleAt, DateTimeOffset NewestSampleAt);

/// <summary>Combines the latest value of each series into fleet-wide figures. Returns null rather than inventing a zero.</summary>
public sealed class FleetMetrics(IEnumerable<LatestMetric> latest)
{
    private readonly ILookup<string, LatestMetric> _byMetric = latest.ToLookup(l => l.Metric);

    public List<LatestMetric> Series(string metric) => _byMetric[metric].ToList();

    public FleetAggregate? Aggregate(string metric, Func<List<LatestMetric>, double?> reduce)
    {
        var rows = Series(metric);
        if (rows.Count == 0 || reduce(rows) is not { } value) return null;
        return new FleetAggregate(value, rows.Select(r => r.DeviceId).Distinct().Count(), rows.Min(r => r.Timestamp), rows.Max(r => r.Timestamp));
    }

    public FleetAggregate? Sum(string metric) => Aggregate(metric, rows => rows.Sum(r => r.Value));

    /// <summary>Average weighted per device, for example CPU usage weighted by core count. Unknown weights count as 1.</summary>
    public FleetAggregate? WeightedAverage(string metric, string weightMetric)
    {
        var weights = _byMetric[weightMetric].ToDictionary(l => l.DeviceId, l => l.Value);
        double Weight(LatestMetric r) => weights.GetValueOrDefault(r.DeviceId, 1);
        return Aggregate(metric, rows => rows.Sum(r => r.Value * Weight(r)) / rows.Sum(Weight));
    }

    /// <summary>
    /// Used as a percentage of total. Only series that report both halves contribute, so the ratio cannot be
    /// skewed by gaps.
    /// </summary>
    public FleetAggregate? Percentage(string usedMetric, string totalMetric)
    {
        var totals = _byMetric[totalMetric].ToDictionary(l => (l.DeviceId, l.DimensionKey), l => l.Value);
        return Aggregate(usedMetric, rows =>
        {
            var paired = rows.Where(r => totals.ContainsKey((r.DeviceId, r.DimensionKey))).ToList();
            var total = paired.Sum(r => totals[(r.DeviceId, r.DimensionKey)]);
            return total > 0 ? paired.Sum(r => r.Value) * 100 / total : null;
        });
    }
}
