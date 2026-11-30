using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed record PlatformSettings(
    int RawRetentionDays, int FiveMinuteRetentionDays, int HourlyRetentionDays, int EventRetentionDays,
    int AlertRetentionDays, int AuditRetentionDays, int OfflineAfterSeconds, int StaleDataSeconds,
    int HeartbeatIntervalSeconds, int NotificationGroupingSeconds)
{
    public static readonly PlatformSettings Default = new(7, 30, 365, 30, 365, 365, 90, 300, 30, 15);

    /// <summary>Allowed range per setting. Raw data is deliberately capped: it must not be kept indefinitely.</summary>
    public static readonly IReadOnlyDictionary<string, (int Min, int Max)> Ranges = new Dictionary<string, (int, int)>
    {
        [nameof(RawRetentionDays)] = (1, 90),
        [nameof(FiveMinuteRetentionDays)] = (7, 365),
        [nameof(HourlyRetentionDays)] = (30, 1825),
        [nameof(EventRetentionDays)] = (1, 365),
        [nameof(AlertRetentionDays)] = (30, 1825),
        [nameof(AuditRetentionDays)] = (90, 3650),
        [nameof(OfflineAfterSeconds)] = (15, 3600),
        [nameof(StaleDataSeconds)] = (30, 86400),
        [nameof(HeartbeatIntervalSeconds)] = (5, 300),
        [nameof(NotificationGroupingSeconds)] = (0, 600),
    };
}

public sealed class SettingsService(NexusDbContext db)
{
    public async Task<PlatformSettings> GetAsync(CancellationToken ct = default)
    {
        var stored = await db.SystemSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        var d = PlatformSettings.Default;
        int Read(string key, int fallback) =>
            stored.TryGetValue(key, out var v) && int.TryParse(v, CultureInfo.InvariantCulture, out var n) ? n : fallback;
        return new PlatformSettings(
            Read(nameof(d.RawRetentionDays), d.RawRetentionDays),
            Read(nameof(d.FiveMinuteRetentionDays), d.FiveMinuteRetentionDays),
            Read(nameof(d.HourlyRetentionDays), d.HourlyRetentionDays),
            Read(nameof(d.EventRetentionDays), d.EventRetentionDays),
            Read(nameof(d.AlertRetentionDays), d.AlertRetentionDays),
            Read(nameof(d.AuditRetentionDays), d.AuditRetentionDays),
            Read(nameof(d.OfflineAfterSeconds), d.OfflineAfterSeconds),
            Read(nameof(d.StaleDataSeconds), d.StaleDataSeconds),
            Read(nameof(d.HeartbeatIntervalSeconds), d.HeartbeatIntervalSeconds),
            Read(nameof(d.NotificationGroupingSeconds), d.NotificationGroupingSeconds));
    }

    /// <summary>Validates and stages user changes. Nothing is committed when any of them is refused.</summary>
    /// <returns>A description of what was applied, for the audit log.</returns>
    public async Task<(string Applied, ServiceError? Error)> ApplyAsync(IReadOnlyDictionary<string, int> changes, CancellationToken ct)
    {
        var applied = new List<string>();
        foreach (var (key, value) in changes)
        {
            var name = key.Length > 0 ? char.ToUpperInvariant(key[0]) + key[1..] : key;
            if (!PlatformSettings.Ranges.TryGetValue(name, out var range)) return ("", ServiceError.Invalid($"Unknown setting '{key}'."));
            if (value < range.Min || value > range.Max) return ("", ServiceError.Invalid($"{key} must be between {range.Min} and {range.Max}."));
            await SetAsync(name, value.ToString(CultureInfo.InvariantCulture), ct);
            applied.Add($"{name}={value}");
        }
        return (string.Join(", ", applied), null);
    }

    public async Task SetAsync(string key, string value, CancellationToken ct = default)
    {
        var row = await db.SystemSettings.FindAsync([key], ct);
        if (row is null) db.SystemSettings.Add(new SystemSetting { Key = key, Value = value });
        else row.Value = value;
    }
}
