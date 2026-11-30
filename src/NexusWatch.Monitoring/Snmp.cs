using System.Net;
using System.Security.Cryptography;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Lextm.SharpSnmpLib.Security;
using NexusWatch.Contracts;

namespace NexusWatch.Monitoring;

public sealed record SnmpTarget(
    string Address, int Port, string Version, bool AllowLegacyV2c, string? Username, string? AuthProtocol,
    string? AuthPassword, string? PrivacyProtocol, string? PrivacyPassword, string? Community, int TimeoutMs, int Retries);

public sealed record SnmpInterface(
    string Name, bool Up, long? SpeedBitsPerSec, ulong? InOctets, ulong? OutOctets, ulong? InErrors, ulong? OutErrors, bool HighCapacityCounters);

public sealed record SnmpSnapshot(
    DateTimeOffset At, string? SystemDescription, string? SystemName, double? UptimeSeconds,
    List<SnmpInterface> Interfaces, double? CpuUsagePercent, List<UnavailableMetricDto> Unavailable);

public interface ISnmpClient
{
    /// <summary>Read-only: only GET and GETBULK requests are ever issued.</summary>
    Task<SnmpSnapshot> ReadAsync(SnmpTarget target, CancellationToken cancellationToken);
}

public sealed class SnmpException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class SnmpClient : ISnmpClient
{
    private const string SysDescr = "1.3.6.1.2.1.1.1.0";
    private const string SysUpTime = "1.3.6.1.2.1.1.3.0";
    private const string SysName = "1.3.6.1.2.1.1.5.0";
    private const string IfEntry = "1.3.6.1.2.1.2.2.1";
    private const string IfXEntry = "1.3.6.1.2.1.31.1.1.1";
    private const string HrProcessorLoad = "1.3.6.1.2.1.25.3.3.1.2";
    private const int MaxRowsPerColumn = 512;

    public static void Validate(SnmpTarget t)
    {
        if (t.Version == "v2c")
        {
            if (!t.AllowLegacyV2c) throw new SnmpException("SNMP v2c is a legacy option and must be explicitly enabled for this device.");
            if (string.IsNullOrEmpty(t.Community)) throw new SnmpException("SNMP v2c requires a community string.");
        }
        else if (t.Version == "v3")
        {
            if (string.IsNullOrEmpty(t.Username)) throw new SnmpException("SNMP v3 requires a user name.");
            if (!string.IsNullOrEmpty(t.PrivacyPassword) && string.IsNullOrEmpty(t.AuthPassword))
                throw new SnmpException("SNMP v3 privacy requires authentication.");
        }
        else throw new SnmpException("SNMP version must be v3 or v2c.");
    }

    public async Task<SnmpSnapshot> ReadAsync(SnmpTarget target, CancellationToken ct)
    {
        Validate(target);
        var addresses = IPAddress.TryParse(target.Address, out var ip) ? [ip] : await Dns.GetHostAddressesAsync(target.Address, ct);
        var endpoint = new IPEndPoint(addresses.First(a => !ProbeRunner.IsForbidden(a)), target.Port);
        var session = new Session(target, endpoint);

        var system = (await session.GetAsync([SysDescr, SysUpTime, SysName], ct)).ToDictionary(v => v.Id.ToString(), v => v.Data);
        var unavailable = new List<UnavailableMetricDto>();

        var names = await session.WalkAsync($"{IfEntry}.2", ct);
        var xNames = await session.WalkAsync($"{IfXEntry}.1", ct);
        var status = await session.WalkAsync($"{IfEntry}.8", ct);
        var speed = await session.WalkAsync($"{IfEntry}.5", ct);
        var highSpeed = await session.WalkAsync($"{IfXEntry}.15", ct);
        var hcIn = await session.WalkAsync($"{IfXEntry}.6", ct);
        var hcOut = await session.WalkAsync($"{IfXEntry}.10", ct);
        var in32 = hcIn.Count == 0 ? await session.WalkAsync($"{IfEntry}.10", ct) : [];
        var out32 = hcOut.Count == 0 ? await session.WalkAsync($"{IfEntry}.16", ct) : [];
        var inErrors = await session.WalkAsync($"{IfEntry}.14", ct);
        var outErrors = await session.WalkAsync($"{IfEntry}.20", ct);

        var interfaces = new List<SnmpInterface>();
        foreach (var (index, data) in names)
        {
            var name = xNames.TryGetValue(index, out var x) && x.ToString().Length > 0 ? x.ToString() : data.ToString();
            long? bits = Number(highSpeed, index) is { } mbps and > 0 ? (long)mbps * 1_000_000
                : Number(speed, index) is { } bps and > 0 and < uint.MaxValue ? (long)bps : null;
            var highCapacity = hcIn.ContainsKey(index);
            interfaces.Add(new SnmpInterface(name, Number(status, index) == 1, bits,
                Number(highCapacity ? hcIn : in32, index), Number(highCapacity ? hcOut : out32, index),
                Number(inErrors, index), Number(outErrors, index), highCapacity));
        }
        if (interfaces.Count == 0)
            unavailable.Add(new(M.SnmpIfUp, CollectorState.Unsupported, "The device returned no IF-MIB interface table."));

        var load = await session.WalkAsync(HrProcessorLoad, ct);
        double? cpu = load.Count > 0 ? load.Keys.Average(k => (double)(Number(load, k) ?? 0)) : null;
        if (cpu is null)
            unavailable.Add(new(M.SnmpCpuUsage, CollectorState.Unsupported, "The device does not expose HOST-RESOURCES-MIB hrProcessorLoad."));

        return new SnmpSnapshot(DateTimeOffset.UtcNow, Text(system, SysDescr), Text(system, SysName),
            system.TryGetValue(SysUpTime, out var up) && up is TimeTicks ticks ? ticks.ToUInt32() / 100.0 : null,
            interfaces, cpu, unavailable);
    }

    private static string? Text(Dictionary<string, ISnmpData> values, string oid) =>
        values.TryGetValue(oid, out var v) && v is OctetString s ? s.ToString() : null;

    private static ulong? Number(Dictionary<string, ISnmpData> column, string index) =>
        column.TryGetValue(index, out var data) ? data switch
        {
            Counter64 c => c.ToUInt64(),
            Counter32 c => c.ToUInt32(),
            Gauge32 g => g.ToUInt32(),
            Integer32 i when i.ToInt32() >= 0 => (ulong)i.ToInt32(),
            _ => null,
        } : null;

    private sealed class Session(SnmpTarget target, IPEndPoint endpoint)
    {
        private ISnmpMessage? _report;

        public async Task<IList<Variable>> GetAsync(string[] oids, CancellationToken ct)
        {
            var variables = oids.Select(o => new Variable(new ObjectIdentifier(o))).ToList();
            var response = await SendAsync(() => target.Version == "v2c"
                ? new GetRequestMessage(Messenger.NextRequestId, VersionCode.V2, new OctetString(target.Community!), variables)
                : new GetRequestMessage(VersionCode.V3, Messenger.NextMessageId, Messenger.NextRequestId,
                    new OctetString(target.Username!), OctetString.Empty, variables, Privacy(), Messenger.MaxMessageSize, _report!), ct);
            return response.Pdu().Variables;
        }

        public async Task<Dictionary<string, ISnmpData>> WalkAsync(string column, CancellationToken ct)
        {
            var rows = new Dictionary<string, ISnmpData>();
            var next = column;
            var prefix = column + ".";
            while (rows.Count < MaxRowsPerColumn)
            {
                var variables = new List<Variable> { new(new ObjectIdentifier(next)) };
                var response = await SendAsync(() => target.Version == "v2c"
                    ? new GetBulkRequestMessage(Messenger.NextRequestId, VersionCode.V2, new OctetString(target.Community!), 0, 20, variables)
                    : new GetBulkRequestMessage(VersionCode.V3, Messenger.NextMessageId, Messenger.NextRequestId,
                        new OctetString(target.Username!), OctetString.Empty, 0, 20, variables, Privacy(), Messenger.MaxMessageSize, _report!), ct);
                var received = response.Pdu().Variables;
                if (received.Count == 0) break;
                foreach (var variable in received)
                {
                    var oid = variable.Id.ToString();
                    if (!oid.StartsWith(prefix, StringComparison.Ordinal) || variable.Data.TypeCode == SnmpType.EndOfMibView || oid == next)
                        return rows;
                    rows[oid[prefix.Length..]] = variable.Data;
                    next = oid;
                }
            }
            return rows;
        }

        private IPrivacyProvider Privacy()
        {
            if (string.IsNullOrEmpty(target.AuthPassword)) return DefaultPrivacyProvider.DefaultPair;
            var password = new OctetString(target.AuthPassword);
#pragma warning disable CS0618 // MD5, SHA-1 and DES remain selectable for older equipment.
            IAuthenticationProvider auth = target.AuthProtocol?.ToUpperInvariant() switch
            {
                "MD5" => new MD5AuthenticationProvider(password),
                "SHA1" or "SHA" => new SHA1AuthenticationProvider(password),
                "SHA512" => new SHA512AuthenticationProvider(password),
                _ => new SHA256AuthenticationProvider(password),
            };
            if (string.IsNullOrEmpty(target.PrivacyPassword)) return new DefaultPrivacyProvider(auth);
            var secret = new OctetString(target.PrivacyPassword);
            return target.PrivacyProtocol?.ToUpperInvariant() switch
            {
                "DES" => new DESPrivacyProvider(secret, auth),
                "AES256" => new AES256PrivacyProvider(secret, auth),
                _ => new AESPrivacyProvider(secret, auth),
            };
#pragma warning restore CS0618
        }

        private async Task<ISnmpMessage> SendAsync(Func<ISnmpMessage> create, CancellationToken ct)
        {
            Exception? last = null;
            for (var attempt = 0; attempt <= Math.Clamp(target.Retries, 0, 5); attempt++)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(target.TimeoutMs);
                try
                {
                    if (target.Version == "v3" && _report is null)
                    {
                        var discovery = Messenger.GetNextDiscovery(SnmpType.GetRequestPdu);
                        _report = await discovery.GetResponseAsync(endpoint, timeout.Token);
                    }
                    var response = await create().GetResponseAsync(endpoint, timeout.Token);
                    if (response.Pdu().TypeCode == SnmpType.ReportPdu)
                    {
                        // Typically a time-window resynchronisation; adopt the new engine state and retry once more.
                        _report = response;
                        response = await create().GetResponseAsync(endpoint, timeout.Token);
                        if (response.Pdu().TypeCode == SnmpType.ReportPdu)
                            throw new SnmpException("SNMP v3 request was rejected: check user name, protocols and passwords.");
                    }
                    if (response.Pdu().ErrorStatus.ToInt32() != 0)
                        throw new SnmpException($"SNMP error status {response.Pdu().ErrorStatus.ToInt32()}.");
                    return response;
                }
                catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
                {
                    last = ex;
                    _report = null;
                }
                catch (Exception ex) when (ex is System.Net.Sockets.SocketException or CryptographicException)
                {
                    last = ex;
                    _report = null;
                }
            }
            var reason = last is OperationCanceledException ? $"no response within {target.TimeoutMs} ms" : last?.Message;
            throw new SnmpException($"SNMP request failed: {reason}.", last);
        }
    }
}

/// <summary>Turns successive SNMP counter readings into rates.</summary>
public static class SnmpRates
{
    public static List<MetricSampleDto> ToSamples(SnmpSnapshot current, SnmpSnapshot? previous)
    {
        var at = current.At;
        var samples = new List<MetricSampleDto> { MetricSampleDto.Of(M.SnmpUp, 1, at) };
        if (current.UptimeSeconds is { } uptime) samples.Add(MetricSampleDto.Of(M.SnmpUptime, uptime, at));
        if (current.CpuUsagePercent is { } cpu) samples.Add(MetricSampleDto.Of(M.SnmpCpuUsage, cpu, at));

        var rebooted = previous?.UptimeSeconds > current.UptimeSeconds;
        var seconds = previous is null ? 0 : (at - previous.At).TotalSeconds;
        var before = previous?.Interfaces.GroupBy(i => i.Name).ToDictionary(g => g.Key, g => g.First());

        foreach (var nic in current.Interfaces)
        {
            var dim = ("interface", nic.Name);
            samples.Add(MetricSampleDto.Of(M.SnmpIfUp, nic.Up ? 1 : 0, at, dim));
            if (nic.InErrors is { } ie) samples.Add(MetricSampleDto.Of(M.SnmpIfRxErrors, ie, at, dim));
            if (nic.OutErrors is { } oe) samples.Add(MetricSampleDto.Of(M.SnmpIfTxErrors, oe, at, dim));
            if (rebooted || seconds <= 0 || before is null || !before.TryGetValue(nic.Name, out var old)) continue;

            var rx = Rate(old.InOctets, nic.InOctets, nic.HighCapacityCounters, seconds);
            var tx = Rate(old.OutOctets, nic.OutOctets, nic.HighCapacityCounters, seconds);
            if (rx is { } r) samples.Add(MetricSampleDto.Of(M.SnmpIfRxBps, r, at, dim));
            if (tx is { } t) samples.Add(MetricSampleDto.Of(M.SnmpIfTxBps, t, at, dim));
            if (nic.SpeedBitsPerSec is { } link and > 0 && rx is not null && tx is not null)
                samples.Add(MetricSampleDto.Of(M.SnmpIfUtilization, Math.Min(100, Math.Max(rx.Value, tx.Value) * 8 * 100 / link), at, dim));
        }
        return samples;
    }

    public static double? Rate(ulong? before, ulong? after, bool is64Bit, double seconds)
    {
        if (before is not { } a || after is not { } b || seconds <= 0) return null;
        if (b >= a) return (b - a) / seconds;
        // A 32-bit counter may wrap once; a 64-bit counter going backwards means it was reset.
        return is64Bit ? null : (uint.MaxValue - a + b + 1) / seconds;
    }
}
