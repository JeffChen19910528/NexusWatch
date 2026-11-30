using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed class DataMaintenanceService(NexusDbContext db, SettingsService settingsService, TimeProvider clock)
{
    private const string Watermark = "internal.rollup_watermark";

    /// <summary>
    /// Recomputes every rollup bucket that received data since the last run, so late samples replayed by a
    /// reconnecting agent are included. Recomputing is idempotent.
    /// </summary>
    public async Task RollupAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var stored = await db.SystemSettings.FindAsync([Watermark], ct);
        // The overlap covers ingestion transactions that committed after the previous run read the table.
        var since = stored is not null && DateTimeOffset.TryParse(stored.Value, CultureInfo.InvariantCulture, out var w)
            ? w.AddMinutes(-2).ToUniversalTime() : DateTimeOffset.UnixEpoch;

        await db.Database.ExecuteSqlAsync(
            $"""
            WITH dirty AS (
              SELECT DISTINCT "DeviceId","Metric","DimensionKey",
                     date_bin(interval '5 minutes', "Timestamp", timestamptz '2000-01-01 00:00:00+00') AS b
              FROM "MetricSamples" WHERE "ReceivedAt" >= {since})
            INSERT INTO "MetricRollups" ("ResolutionSeconds","DeviceId","Metric","DimensionKey","BucketStart","Min","Max","Sum","Count")
            SELECT 300, d."DeviceId", d."Metric", d."DimensionKey", d.b, min(s."Value"), max(s."Value"), sum(s."Value"), count(*)
            FROM dirty d JOIN "MetricSamples" s
              ON s."DeviceId" = d."DeviceId" AND s."Metric" = d."Metric" AND s."DimensionKey" = d."DimensionKey"
             AND s."Timestamp" >= d.b AND s."Timestamp" < d.b + interval '5 minutes'
            GROUP BY d."DeviceId", d."Metric", d."DimensionKey", d.b
            ON CONFLICT ("ResolutionSeconds","DeviceId","Metric","DimensionKey","BucketStart")
            DO UPDATE SET "Min" = excluded."Min", "Max" = excluded."Max", "Sum" = excluded."Sum", "Count" = excluded."Count"
            """, ct);

        await db.Database.ExecuteSqlAsync(
            $"""
            WITH dirty AS (
              SELECT DISTINCT "DeviceId","Metric","DimensionKey",
                     date_bin(interval '1 hour', "Timestamp", timestamptz '2000-01-01 00:00:00+00') AS b
              FROM "MetricSamples" WHERE "ReceivedAt" >= {since})
            INSERT INTO "MetricRollups" ("ResolutionSeconds","DeviceId","Metric","DimensionKey","BucketStart","Min","Max","Sum","Count")
            SELECT 3600, d."DeviceId", d."Metric", d."DimensionKey", d.b, min(r."Min"), max(r."Max"), sum(r."Sum"), sum(r."Count")
            FROM dirty d JOIN "MetricRollups" r
              ON r."ResolutionSeconds" = 300 AND r."DeviceId" = d."DeviceId" AND r."Metric" = d."Metric"
             AND r."DimensionKey" = d."DimensionKey" AND r."BucketStart" >= d.b AND r."BucketStart" < d.b + interval '1 hour'
            GROUP BY d."DeviceId", d."Metric", d."DimensionKey", d.b
            ON CONFLICT ("ResolutionSeconds","DeviceId","Metric","DimensionKey","BucketStart")
            DO UPDATE SET "Min" = excluded."Min", "Max" = excluded."Max", "Sum" = excluded."Sum", "Count" = excluded."Count"
            """, ct);

        await settingsService.SetAsync(Watermark, now.ToString("O", CultureInfo.InvariantCulture), ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task ApplyRetentionAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var s = await settingsService.GetAsync(ct);

        // Cut on an hour boundary so an hourly bucket is never rebuilt from partially deleted raw data.
        var cutoff = now.AddDays(-s.RawRetentionDays);
        var rawCutoff = new DateTimeOffset(cutoff.Year, cutoff.Month, cutoff.Day, cutoff.Hour, 0, 0, TimeSpan.Zero);
        await db.MetricSamples.Where(x => x.Timestamp < rawCutoff).ExecuteDeleteAsync(ct);

        var fiveCutoff = now.AddDays(-s.FiveMinuteRetentionDays);
        await db.MetricRollups.Where(x => x.ResolutionSeconds == 300 && x.BucketStart < fiveCutoff).ExecuteDeleteAsync(ct);
        var hourCutoff = now.AddDays(-s.HourlyRetentionDays);
        await db.MetricRollups.Where(x => x.ResolutionSeconds == 3600 && x.BucketStart < hourCutoff).ExecuteDeleteAsync(ct);
        await db.LatestMetrics.Where(x => x.Timestamp < rawCutoff).ExecuteDeleteAsync(ct);

        var eventCutoff = now.AddDays(-s.EventRetentionDays);
        await db.DeviceEvents.Where(x => x.Timestamp < eventCutoff).ExecuteDeleteAsync(ct);
        var alertCutoff = now.AddDays(-s.AlertRetentionDays);
        await db.Alerts.Where(x => x.Status == AlertStatus.Resolved && x.ResolvedAt < alertCutoff).ExecuteDeleteAsync(ct);
        await db.NotificationHistory.Where(x => x.Status != NotificationStatus.Pending && x.CreatedAt < alertCutoff).ExecuteDeleteAsync(ct);
        var auditCutoff = now.AddDays(-s.AuditRetentionDays);
        await db.AuditLogs.Where(x => x.At < auditCutoff).ExecuteDeleteAsync(ct);
        var tokenCutoff = now.AddDays(-30);
        await db.EnrollmentTokens.Where(x => x.ExpiresAt < tokenCutoff).ExecuteDeleteAsync(ct);
    }
}
