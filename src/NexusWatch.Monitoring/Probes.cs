using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace NexusWatch.Monitoring;

public enum ProbeKind { Icmp, Tcp, Http, Dns, SqlServer }

public sealed record ProbeSpec(ProbeKind Kind, string Target, int? Port, string? Expectation, int TimeoutMs, int Retries);

/// <param name="Supported">False when this host cannot perform the check at all. That says nothing about the target.</param>
public sealed record ProbeResult(bool Up, double? ResponseMs, double? PacketLossPercent, string Message, bool Supported = true);

public interface IProbeRunner
{
    Task<ProbeResult> RunAsync(ProbeSpec spec, CancellationToken cancellationToken);
}

/// <summary>Read-only checks against one explicitly configured target each. Nothing here enumerates networks.</summary>
public sealed class ProbeRunner : IProbeRunner
{
    private const int PingCount = 5;

    public async Task<ProbeResult> RunAsync(ProbeSpec spec, CancellationToken cancellationToken)
    {
        if (spec.Kind == ProbeKind.Icmp) return await PingAsync(spec, cancellationToken);

        ProbeResult result = new(false, null, null, "Not run");
        for (var attempt = 0; attempt <= Math.Clamp(spec.Retries, 0, 5); attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(spec.TimeoutMs);
            try
            {
                result = spec.Kind switch
                {
                    ProbeKind.Tcp => await TcpAsync(spec, timeout.Token),
                    ProbeKind.Http => await HttpAsync(spec, timeout.Token),
                    ProbeKind.Dns => await DnsAsync(spec, timeout.Token),
                    ProbeKind.SqlServer => await SqlServerAsync(spec, timeout.Token),
                    _ => new ProbeResult(false, null, null, "Unknown probe type"),
                };
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                result = new ProbeResult(false, null, null, $"Timed out after {spec.TimeoutMs} ms");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                result = new ProbeResult(false, null, null, ex.GetBaseException().Message);
            }
            if (result.Up) break;
        }
        return result;
    }

    private static async Task<ProbeResult> PingAsync(ProbeSpec spec, CancellationToken ct)
    {
        IPAddress target;
        try { target = (await ResolveAllowedAsync(spec.Target, ct))[0]; }
        catch (Exception ex) when (ex is SocketException or InvalidOperationException or ArgumentException)
        {
            return new ProbeResult(false, null, 100, ex.GetBaseException().Message);
        }
        using var ping = new Ping();
        var replies = new List<long>();
        string? lastError = null;
        for (var i = 0; i < PingCount; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var reply = await ping.SendPingAsync(target, TimeSpan.FromMilliseconds(spec.TimeoutMs), cancellationToken: ct);
                if (reply.Status == IPStatus.Success) replies.Add(reply.RoundtripTime);
                else lastError = reply.Status.ToString();
            }
            catch (PingException ex) when (ex.InnerException is not PlatformNotSupportedException)
            {
                lastError = ex.GetBaseException().Message;
            }
            catch (Exception ex) when (ex is PlatformNotSupportedException || ex.InnerException is PlatformNotSupportedException)
            {
                return new ProbeResult(false, null, null,
                    $"ICMP cannot be performed on the monitoring server: {ex.GetBaseException().Message} Install the ping utility (iputils-ping).", Supported: false);
            }
        }
        var loss = 100.0 * (PingCount - replies.Count) / PingCount;
        return replies.Count > 0
            ? new ProbeResult(true, replies.Average(), loss, $"{replies.Count}/{PingCount} replies")
            : new ProbeResult(false, null, loss, $"No replies: {lastError}");
    }

    /// <summary>Link-local addresses (including cloud metadata services) are never valid monitoring targets.</summary>
    public static bool IsForbidden(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return address.IsIPv6LinkLocal || address.IsIPv6Multicast || address.Equals(Ipv6Metadata);
        var b = address.GetAddressBytes();
        return (b[0] == 169 && b[1] == 254) || b[0] >= 224;
    }

    /// <summary>The IPv6 cloud metadata address is a unique-local one, so no range check catches it.</summary>
    private static readonly IPAddress Ipv6Metadata = IPAddress.Parse("fd00:ec2::254");

    public static async Task<IPAddress[]> ResolveAllowedAsync(string host, CancellationToken ct)
    {
        var addresses = IPAddress.TryParse(host, out var ip) ? [ip] : await Dns.GetHostAddressesAsync(host, ct);
        var allowed = addresses.Where(a => !IsForbidden(a)).ToArray();
        return allowed.Length > 0 ? allowed : throw new InvalidOperationException("Target resolves only to disallowed (link-local or multicast) addresses.");
    }

    /// <summary>
    /// The only way the server opens a TCP connection to a configured target. The address that was checked is
    /// the address that is connected to, so a DNS answer cannot change in between.
    /// </summary>
    public static async Task<Socket> ConnectAsync(string host, int port, CancellationToken ct)
    {
        var addresses = await ResolveAllowedAsync(host, ct);
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, port, ct);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static async Task<ProbeResult> TcpAsync(ProbeSpec spec, CancellationToken ct)
    {
        if (spec.Port is not { } port) return new ProbeResult(false, null, null, "A port is required for TCP checks.");
        var watch = Stopwatch.StartNew();
        using var socket = await ConnectAsync(spec.Target, port, ct);
        return new ProbeResult(true, watch.Elapsed.TotalMilliseconds, null, $"TCP port {port} accepted the connection");
    }

    private static async Task<ProbeResult> HttpAsync(ProbeSpec spec, CancellationToken ct)
    {
        if (!Uri.TryCreate(spec.Target, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return new ProbeResult(false, null, null, "Target must be an absolute http or https URL.");

        // A new handler per check so that DNS and the TLS handshake are exercised every time.
        using var handler = new SocketsHttpHandler
        {
            MaxAutomaticRedirections = 5,
            UseProxy = false,
            ConnectCallback = async (context, token) =>
                new NetworkStream(await ConnectAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, token), ownsSocket: true),
        };
        using var client = new HttpClient(handler);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NexusWatch/1.0");
        var watch = Stopwatch.StartNew();
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        var elapsed = watch.Elapsed.TotalMilliseconds;
        var status = (int)response.StatusCode;
        var up = int.TryParse(spec.Expectation, out var expected) ? status == expected : status is >= 200 and < 400;
        return new ProbeResult(up, elapsed, null, $"HTTP {status} {response.ReasonPhrase}");
    }

    private static async Task<ProbeResult> DnsAsync(ProbeSpec spec, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(spec.Expectation)) return new ProbeResult(false, null, null, "A record name to resolve is required.");
        var server = (await ResolveAllowedAsync(spec.Target, ct))[0];
        var id = (ushort)RandomNumberGenerator.GetInt32(1, ushort.MaxValue);
        var query = BuildDnsQuery(id, spec.Expectation);

        using var udp = new UdpClient(server.AddressFamily);
        udp.Connect(server, spec.Port ?? 53);
        var watch = Stopwatch.StartNew();
        await udp.SendAsync(query, ct);
        var reply = (await udp.ReceiveAsync(ct)).Buffer;
        var elapsed = watch.Elapsed.TotalMilliseconds;

        if (reply.Length < 12 || (reply[0] << 8 | reply[1]) != id || (reply[2] & 0x80) == 0)
            return new ProbeResult(false, elapsed, null, "Invalid DNS response");
        var rcode = reply[3] & 0x0F;
        var answers = reply[6] << 8 | reply[7];
        if (rcode != 0) return new ProbeResult(false, elapsed, null, $"DNS server returned response code {rcode}");
        return answers > 0
            ? new ProbeResult(true, elapsed, null, $"{answers} answer record(s)")
            : new ProbeResult(false, elapsed, null, "DNS response contained no answers");
    }

    public static byte[] BuildDnsQuery(ushort id, string name)
    {
        using var stream = new MemoryStream();
        stream.Write([(byte)(id >> 8), (byte)id, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0]);
        foreach (var label in name.TrimEnd('.').Split('.'))
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            if (bytes.Length is 0 or > 63) throw new ArgumentException("Invalid DNS name.");
            stream.WriteByte((byte)bytes.Length);
            stream.Write(bytes);
        }
        stream.Write([0, 0, 1, 0, 1]); // root, type A, class IN
        return stream.ToArray();
    }

    /// <summary>Sends a TDS PRELOGIN. It proves a SQL Server answers on the port without using any credential.</summary>
    private static async Task<ProbeResult> SqlServerAsync(ProbeSpec spec, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        using var socket = await ConnectAsync(spec.Target, spec.Port ?? 1433, ct);
        await using var stream = new NetworkStream(socket);
        byte[] prelogin =
        [
            0x12, 0x01, 0x00, 0x1A, 0x00, 0x00, 0x00, 0x00, // header, length 26
            0x00, 0x00, 0x0B, 0x00, 0x06,                   // VERSION at 11, length 6
            0x01, 0x00, 0x11, 0x00, 0x01,                   // ENCRYPTION at 17, length 1
            0xFF,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x02,                                           // ENCRYPT_NOT_SUP
        ];
        await stream.WriteAsync(prelogin, ct);
        var header = new byte[8];
        await stream.ReadExactlyAsync(header, ct);
        var length = header[2] << 8 | header[3];
        if (header[0] != 0x04 || length is <= 8 or > 4096)
            return new ProbeResult(false, watch.Elapsed.TotalMilliseconds, null, "The port is open but did not answer as SQL Server.");
        await stream.ReadExactlyAsync(new byte[length - 8], ct);
        return new ProbeResult(true, watch.Elapsed.TotalMilliseconds, null,
            "SQL Server answered the TDS pre-login (database login and query health are not checked)");
    }
}
