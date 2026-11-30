using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

public sealed class AuditService(NexusDbContext db, IHttpContextAccessor http, TimeProvider clock)
{
    /// <summary>Adds an entry to the current unit of work; the caller's SaveChanges commits it atomically.</summary>
    public void Add(string action, string targetType, object? targetId = null, string? detail = null, bool success = true, string? actor = null)
    {
        var context = http.HttpContext;
        db.AuditLogs.Add(new AuditLog
        {
            At = clock.GetUtcNow(),
            Actor = actor ?? context?.User.Identity?.Name ?? "system",
            Action = action,
            TargetType = targetType,
            TargetId = targetId?.ToString(),
            Success = success,
            Detail = detail is null ? null : Redactor.Redact(detail),
            RemoteIp = context?.Connection.RemoteIpAddress?.ToString(),
        });
    }

    public async Task WriteAsync(string action, string targetType, object? targetId = null, string? detail = null, bool success = true, string? actor = null)
    {
        Add(action, targetType, targetId, detail, success, actor);
        await db.SaveChangesAsync();
    }
}
