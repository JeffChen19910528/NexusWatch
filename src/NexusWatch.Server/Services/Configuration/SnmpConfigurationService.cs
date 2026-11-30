using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

public sealed record SnmpRequest(
    string Address, int Port, string Version, bool AllowLegacyV2c, string? Username, string? AuthProtocol, string? AuthPassword,
    string? PrivacyProtocol, string? PrivacyPassword, string? Community, int IntervalSeconds, int TimeoutMs, int Retries, bool Enabled);

public sealed class SnmpConfigurationService(
    NexusDbContext db, SecretProtector protector, SnmpState state, SeriesRetirementService retirement, AuditService audit)
{
    public async Task<ServiceError?> ConfigureAsync(Guid deviceId, SnmpRequest r, CancellationToken ct)
    {
        if (!await db.Devices.AnyAsync(d => d.Id == deviceId, ct)) return ServiceError.NotFound;
        var item = await db.NetworkDevices.FindAsync([deviceId], ct);
        var isNew = item is null;
        item ??= new NetworkDevice { DeviceId = deviceId };

        // A stored secret must never be sent to a different address than the one it was entered for.
        var hasNewSecret = !string.IsNullOrEmpty(r.AuthPassword) || !string.IsNullOrEmpty(r.Community);
        if (!isNew && item.Address != r.Address && !hasNewSecret && (item.ProtectedAuthPassword ?? item.ProtectedCommunity) is not null)
            return ServiceError.Invalid("Enter the SNMP secrets again when changing the address.");

        Apply(item, r);
        if (MissingSecret(item) is { } problem) return ServiceError.Invalid(problem);

        if (isNew) db.NetworkDevices.Add(item);
        state.Forget(deviceId);
        audit.Add("snmp.configure", "device", deviceId, $"{item.Address}:{item.Port} {item.Version}");
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<ServiceError?> RemoveAsync(Guid deviceId, CancellationToken ct)
    {
        var item = await db.NetworkDevices.FindAsync([deviceId], ct);
        if (item is null) return ServiceError.NotFound;
        db.NetworkDevices.Remove(item);
        await retirement.RetireAsync(deviceId, "snmp.", null, ct);
        audit.Add("snmp.remove", "device", deviceId);
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Secrets left empty keep the stored value; secrets of a protocol no longer selected are dropped.</summary>
    private void Apply(NetworkDevice item, SnmpRequest r)
    {
        item.Address = r.Address; item.Port = r.Port; item.Version = r.Version; item.AllowLegacyV2c = r.AllowLegacyV2c;
        item.Username = r.Username; item.AuthProtocol = r.AuthProtocol; item.PrivacyProtocol = r.PrivacyProtocol;
        item.ProtectedAuthPassword = string.IsNullOrEmpty(r.AuthProtocol) ? null : protector.Protect(r.AuthPassword, item.ProtectedAuthPassword);
        item.ProtectedPrivacyPassword = string.IsNullOrEmpty(r.PrivacyProtocol) ? null : protector.Protect(r.PrivacyPassword, item.ProtectedPrivacyPassword);
        item.ProtectedCommunity = r.Version == "v2c" ? protector.Protect(r.Community, item.ProtectedCommunity) : null;
        item.IntervalSeconds = r.IntervalSeconds; item.TimeoutMs = r.TimeoutMs; item.Retries = r.Retries; item.Enabled = r.Enabled;
        item.LastPolled = null;
    }

    private static string? MissingSecret(NetworkDevice item) => item switch
    {
        { Version: "v2c", ProtectedCommunity: null } => "A community string is required.",
        { ProtectedAuthPassword: null } when !string.IsNullOrEmpty(item.AuthProtocol) => "An authentication password is required.",
        { ProtectedPrivacyPassword: null } when !string.IsNullOrEmpty(item.PrivacyProtocol) => "A privacy password is required.",
        _ => null,
    };
}
