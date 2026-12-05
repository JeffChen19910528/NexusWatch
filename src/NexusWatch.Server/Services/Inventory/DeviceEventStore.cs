using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

public sealed class DeviceEventStore(NexusDbContext db)
{
    /// <summary>Writes immediately, in one statement. A replayed event is ignored by its per-device source key.</summary>
    public async Task InsertAsync(Guid deviceId, IReadOnlyList<DeviceEventDto> events, CancellationToken ct)
    {
        if (events.Count == 0) return;
        var rows = events.Take(ProtocolLimits.MaxEvents).ToList();
        NpgsqlParameter Texts(string name, Func<DeviceEventDto, string> value) =>
            new(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = rows.Select(value).ToArray() };

        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "DeviceEvents" ("DeviceId","SourceKey","Source","Level","Message","EventId","Timestamp")
            SELECT @device, k, s, l, m, i, t FROM unnest(@keys, @sources, @levels, @messages, @ids, @times) AS x(k, s, l, m, i, t)
            ON CONFLICT ("DeviceId","SourceKey") DO NOTHING
            """,
            new object[]
            {
                new NpgsqlParameter("device", deviceId),
                Texts("keys", e => StorageText.Clean(e.SourceKey, 300) ?? ""),
                Texts("sources", e => StorageText.Clean(e.Source, 200) ?? ""),
                Texts("levels", e => StorageText.Clean(e.Level, 32) ?? ""),
                Texts("messages", e => Redactor.Redact(StorageText.Clean(e.Message, 4000) ?? "")),
                new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Integer) { Value = rows.Select(e => e.EventId).ToArray() },
                new NpgsqlParameter("times", NpgsqlDbType.Array | NpgsqlDbType.TimestampTz)
                    { Value = rows.Select(e => e.Timestamp.ToUniversalTime()).ToArray() },
            }, ct);
    }
}
