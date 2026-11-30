using FluentValidation;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

public sealed class SnmpValidator : AbstractValidator<SnmpRequest>
{
    public SnmpValidator()
    {
        RuleFor(x => x.Address).NotEmpty().Must(HostRules.IsSingleHost)
            .WithMessage("A single host name or IP address is required.");
        RuleFor(x => x.Port).InclusiveBetween(1, 65535);
        RuleFor(x => x.Version).Must(v => v is "v3" or "v2c");
        RuleFor(x => x.AllowLegacyV2c).Equal(true).When(x => x.Version == "v2c")
            .WithMessage("SNMP v2c is insecure and must be explicitly allowed.");
        RuleFor(x => x.Username).NotEmpty().When(x => x.Version == "v3");
        RuleFor(x => x.Username).MaximumLength(128);
        RuleFor(x => x.AuthProtocol).Must(p => string.IsNullOrEmpty(p) || p is "MD5" or "SHA1" or "SHA256" or "SHA512");
        RuleFor(x => x.PrivacyProtocol).Must(p => string.IsNullOrEmpty(p) || p is "DES" or "AES" or "AES256");
        RuleFor(x => x.AuthPassword).MinimumLength(8).MaximumLength(256).When(x => !string.IsNullOrEmpty(x.AuthPassword));
        RuleFor(x => x.PrivacyPassword).MinimumLength(8).MaximumLength(256).When(x => !string.IsNullOrEmpty(x.PrivacyPassword));
        RuleFor(x => x.Community).MaximumLength(128);
        RuleFor(x => x.IntervalSeconds).InclusiveBetween(15, 86400);
        RuleFor(x => x.TimeoutMs).InclusiveBetween(200, 30000);
        RuleFor(x => x.Retries).InclusiveBetween(0, 5);
    }
}

/// <summary>Network interfaces and SNMP devices.</summary>
public static class NetworkApi
{
    public static void MapNetworkApi(this IEndpointRouteBuilder app)
    {
        var network = app.MapGroup("/api/v1/network").RequireAuthorization(Perm.Read);

        network.MapGet("/interfaces", async (NexusDbContext db, CancellationToken ct, Guid? deviceId, int? page, int? pageSize) =>
            Results.Ok(await (from n in db.NetworkInterfaces.AsNoTracking()
                join d in db.Devices on n.DeviceId equals d.Id
                where deviceId == null || n.DeviceId == deviceId
                orderby d.Name, n.Name
                select new { n.DeviceId, deviceName = d.Name, n.Name, n.Description, n.Status, n.SpeedBitsPerSec, n.MacAddress, n.IpAddresses, n.Origin, n.CollectedAt })
                .ToPagedAsync(page, pageSize, ct)));

        network.MapGet("/devices", async (NexusDbContext db, CancellationToken ct) => Results.Ok(
            await db.NetworkDevices.AsNoTracking().OrderBy(n => n.Device!.Name).Select(n => new
            {
                n.DeviceId, deviceName = n.Device!.Name, n.Address, n.Port, n.Version, n.AllowLegacyV2c, n.Username, n.AuthProtocol,
                hasAuthPassword = n.ProtectedAuthPassword != null, n.PrivacyProtocol, hasPrivacyPassword = n.ProtectedPrivacyPassword != null,
                hasCommunity = n.ProtectedCommunity != null, n.IntervalSeconds, n.TimeoutMs, n.Retries, n.Enabled, n.LastPolled,
                n.Reachable, n.Diagnostic, n.SystemDescription,
            }).ToListAsync(ct)));

        network.MapPut("/devices/{deviceId:guid}/snmp",
            async (Guid deviceId, SnmpRequest r, SnmpConfigurationService snmp, CancellationToken ct) =>
                (await snmp.ConfigureAsync(deviceId, r, ct)).NoContent())
            .RequireAuthorization(Perm.ProbesManage).Validate<SnmpRequest>();

        network.MapDelete("/devices/{deviceId:guid}/snmp",
            async (Guid deviceId, SnmpConfigurationService snmp, CancellationToken ct) =>
                (await snmp.RemoveAsync(deviceId, ct)).NoContent())
            .RequireAuthorization(Perm.ProbesManage);
    }
}
