using Microsoft.EntityFrameworkCore;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

/// <summary>Alerts raised per hour or day, by severity.</summary>
public sealed class AlertFrequencyQuery(NexusDbContext db)
{
    public async Task<object> GetAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var hourly = end - start <= TimeSpan.FromHours(48);
        var rows = await db.Alerts.Where(a => a.TriggeredAt >= start && a.TriggeredAt <= end)
            .Select(a => new { a.TriggeredAt, a.Severity }).ToListAsync(ct);
        return new
        {
            from = start, to = end, bucket = hourly ? "hour" : "day",
            items = rows.GroupBy(r =>
                {
                    var t = r.TriggeredAt.ToUniversalTime();
                    return (At: new DateTimeOffset(t.Year, t.Month, t.Day, hourly ? t.Hour : 0, 0, 0, TimeSpan.Zero), r.Severity);
                })
                .Select(g => new { t = g.Key.At, severity = g.Key.Severity, count = g.Count() }).OrderBy(x => x.t),
        };
    }
}
