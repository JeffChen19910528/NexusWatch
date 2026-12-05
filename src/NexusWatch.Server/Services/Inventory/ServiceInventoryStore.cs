using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Services;

public sealed class ServiceInventoryStore(NexusDbContext db)
{
    private sealed record Row(string Name, string DisplayName, string State, string? StartMode, string? Detail);

    /// <summary>
    /// Replaces a device's service list with three set-based statements. A host reports hundreds of services
    /// every interval, so loading and tracking each row would dominate ingestion.
    /// </summary>
    public async Task ApplyAsync(Guid deviceId, List<ServiceDto> services, DateTimeOffset at, CancellationToken ct)
    {
        var rows = services.Select(s =>
            {
                var name = StorageText.Clean(s.Name, 256) ?? "";
                return new Row(name, StorageText.Clean(s.DisplayName, 400) ?? name, s.State.ToString(),
                    StorageText.Clean(s.StartMode, 32), StorageText.Clean(s.Detail, 400));
            })
            .DistinctBy(r => r.Name).OrderBy(r => r.Name, StringComparer.Ordinal).ToList();

        static NpgsqlParameter Texts(string name, IEnumerable<string?> values) =>
            new(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = values.ToArray() };
        // A parameter object belongs to one command, so each statement gets its own.
        object[] Scope() =>
            [new NpgsqlParameter("device", deviceId), new NpgsqlParameter("at", at), Texts("names", rows.Select(r => r.Name))];

        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "MonitoredServices"
              ("DeviceId","Name","DisplayName","State","StartMode","Detail","IsWatched","CollectedAt","LastRunningAt")
            SELECT @device, n, d, s, m, i, false, @at, CASE WHEN s = 'Running' THEN @at END
            FROM unnest(@names, @displays, @states, @modes, @details) AS x(n, d, s, m, i)
            ON CONFLICT ("DeviceId","Name") DO UPDATE
            SET "DisplayName" = excluded."DisplayName", "State" = excluded."State", "StartMode" = excluded."StartMode",
                "Detail" = excluded."Detail", "CollectedAt" = excluded."CollectedAt",
                "LastRunningAt" = coalesce(excluded."LastRunningAt", "MonitoredServices"."LastRunningAt")
            """,
            [.. Scope(), Texts("displays", rows.Select(r => r.DisplayName)), Texts("states", rows.Select(r => r.State)),
             Texts("modes", rows.Select(r => r.StartMode)), Texts("details", rows.Select(r => r.Detail))], ct);

        await db.Database.ExecuteSqlRawAsync(
            """DELETE FROM "MonitoredServices" WHERE "DeviceId" = @device AND NOT "IsWatched" AND NOT ("Name" = ANY(@names))""",
            Scope(), ct);

        // A watched service that disappears stays visible, so its absence is not silently forgotten.
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE "MonitoredServices" SET "State" = 'Other', "Detail" = 'Not reported by the latest collection', "CollectedAt" = @at
            WHERE "DeviceId" = @device AND "IsWatched" AND NOT ("Name" = ANY(@names))
            """,
            Scope(), ct);
    }
}
