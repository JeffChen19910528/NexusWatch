namespace NexusWatch.Server.Api;

/// <summary>The range=/from=/to= query parameters shared by history and analytics endpoints.</summary>
public static class TimeRange
{
    public const string Error = "Use range=1h|6h|24h|7d|30d, or from/to with from earlier than to.";

    /// <summary>Rejects instants whose arithmetic or conversion to UTC would overflow.</summary>
    public static bool IsPlausible(DateTimeOffset? value) => value is not { } v || v.Year is >= 2000 and <= 9000;

    public static bool TryParse(string? range, DateTimeOffset? from, DateTimeOffset? to, DateTimeOffset now,
        out DateTimeOffset start, out DateTimeOffset end)
    {
        end = now;
        start = now;
        if (!IsPlausible(from) || !IsPlausible(to)) return false;
        TimeSpan? preset = (range ?? (from is null ? "1h" : "custom")) switch
        {
            "1h" => TimeSpan.FromHours(1), "6h" => TimeSpan.FromHours(6), "24h" => TimeSpan.FromHours(24),
            "7d" => TimeSpan.FromDays(7), "30d" => TimeSpan.FromDays(30), _ => null,
        };
        if (preset is { } p) { start = now - p; return true; }
        if (range is not (null or "custom") || from is null) return false;
        start = from.Value.ToUniversalTime();
        end = (to ?? now).ToUniversalTime();
        return end > start && end - start <= TimeSpan.FromDays(1825);
    }
}
