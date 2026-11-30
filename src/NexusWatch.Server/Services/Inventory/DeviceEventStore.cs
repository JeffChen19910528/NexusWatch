using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

public sealed class DeviceEventStore(NexusDbContext db)
{
    /// <summary>Writes immediately. A replayed event is ignored by its per-device source key.</summary>
    public async Task InsertAsync(Guid deviceId, IReadOnlyList<DeviceEventDto> events, CancellationToken ct)
    {
        foreach (var e in events.Take(ProtocolLimits.MaxEvents))
        {
            var message = Redactor.Redact(StorageText.Clean(e.Message, 4000) ?? "");
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO "DeviceEvents" ("DeviceId","SourceKey","Source","Level","Message","EventId","Timestamp")
                VALUES ({deviceId},{StorageText.Clean(e.SourceKey, 300) ?? ""},{StorageText.Clean(e.Source, 200) ?? ""},{StorageText.Clean(e.Level, 32) ?? ""},{message},{e.EventId},{e.Timestamp.ToUniversalTime()})
                ON CONFLICT ("DeviceId","SourceKey") DO NOTHING
                """, ct);
        }
    }
}
