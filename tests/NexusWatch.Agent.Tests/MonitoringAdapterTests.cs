using System.Net;
using System.Net.Sockets;
using System.Text;
using NexusWatch.Contracts;
using NexusWatch.Monitoring;

namespace NexusWatch.Agent.Tests;

public class ProbeTests
{
    private readonly ProbeRunner _runner = new();

    private Task<ProbeResult> Run(ProbeKind kind, string target, int? port = null, string? expectation = null, int timeout = 2000) =>
        _runner.RunAsync(new ProbeSpec(kind, target, port, expectation, timeout, 0), default);

    private static (TcpListener, int) Listen()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return (listener, ((IPEndPoint)listener.LocalEndpoint).Port);
    }

    private static Task Serve(TcpListener listener, Func<NetworkStream, Task> handle) => Task.Run(async () =>
    {
        using var client = await listener.AcceptTcpClientAsync();
        await handle(client.GetStream());
    });

    [Fact]
    public async Task Tcp_reports_open_and_closed_ports()
    {
        var (listener, port) = Listen();
        Assert.True((await Run(ProbeKind.Tcp, "127.0.0.1", port)).Up);
        listener.Stop();
        var closed = await Run(ProbeKind.Tcp, "127.0.0.1", port);
        Assert.False(closed.Up);
        Assert.NotEmpty(closed.Message);
    }

    [Fact]
    public async Task Icmp_reports_latency_and_packet_loss()
    {
        var result = await Run(ProbeKind.Icmp, "127.0.0.1");
        if (!result.Supported)
        {
            // A host without a ping facility must say so, and must not report packet loss it never measured.
            Assert.Null(result.PacketLossPercent);
            Assert.Contains("ping utility", result.Message);
            return;
        }
        Assert.True(result.Up, result.Message);
        Assert.Equal(0, result.PacketLossPercent);
        Assert.NotNull(result.ResponseMs);
    }

    [Theory]
    [InlineData("200 OK", null, true)]
    [InlineData("503 Service Unavailable", null, false)]
    [InlineData("401 Unauthorized", "401", true)]
    public async Task Http_status_decides_availability(string status, string? expected, bool up)
    {
        var (listener, port) = Listen();
        var server = Serve(listener, async s =>
        {
            _ = await s.ReadAsync(new byte[4096]);
            await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
        });
        var result = await Run(ProbeKind.Http, $"http://127.0.0.1:{port}/health", expectation: expected);
        await server;
        listener.Stop();
        Assert.Equal(up, result.Up);
        Assert.Contains(status[..3], result.Message);
    }

    [Theory]
    [InlineData(ProbeKind.Http, "http://169.254.169.254/latest/meta-data", null)]
    [InlineData(ProbeKind.Tcp, "169.254.169.254", 80)]
    public async Task Link_local_and_metadata_addresses_are_refused(ProbeKind kind, string target, int? port)
    {
        var result = await Run(kind, target, port);
        Assert.False(result.Up);
        Assert.Contains("disallowed", result.Message);
    }

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(3, 0, false)]
    [InlineData(0, 0, false)]
    public async Task Dns_requires_a_successful_answer(int rcode, int answers, bool up)
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)server.Client.LocalEndPoint!).Port;
        var respond = Task.Run(async () =>
        {
            var request = await server.ReceiveAsync();
            var reply = (byte[])request.Buffer.Clone();
            reply[2] = 0x81;
            reply[3] = (byte)(0x80 | rcode);
            reply[7] = (byte)answers;
            await server.SendAsync(reply, request.RemoteEndPoint);
        });
        var result = await Run(ProbeKind.Dns, "127.0.0.1", port, "intranet.example");
        await respond;
        Assert.Equal(up, result.Up);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Sql_server_check_requires_a_tds_response(bool isSqlServer)
    {
        var (listener, port) = Listen();
        var server = Serve(listener, async s =>
        {
            var header = new byte[26];
            await s.ReadExactlyAsync(header);
            byte[] reply = isSqlServer ? [0x04, 0x01, 0x00, 0x0A, 0, 0, 1, 0, 0xFF, 0x00] : Encoding.ASCII.GetBytes("SSH-2.0-OpenSSH\r\n");
            await s.WriteAsync(reply);
        });
        var result = await Run(ProbeKind.SqlServer, "127.0.0.1", port);
        await server;
        listener.Stop();
        Assert.Equal(isSqlServer, result.Up);
    }

    [Fact]
    public async Task An_unresponsive_endpoint_times_out()
    {
        var (listener, port) = Listen();
        var result = await Run(ProbeKind.Http, $"http://127.0.0.1:{port}/", timeout: 300);
        listener.Stop();
        Assert.False(result.Up);
        Assert.Contains("Timed out", result.Message);
    }
}

public class SnmpLogicTests
{
    private static SnmpTarget Target(string version, bool legacy = false, string? user = null, string? community = null, string? privacy = null) =>
        new("127.0.0.1", 161, version, legacy, user, "SHA256", null, "AES", privacy, community, 500, 0);

    [Fact]
    public void V2c_must_be_explicitly_enabled()
    {
        Assert.Throws<SnmpException>(() => SnmpClient.Validate(Target("v2c", community: "public")));
        SnmpClient.Validate(Target("v2c", legacy: true, community: "public"));
        Assert.Throws<SnmpException>(() => SnmpClient.Validate(Target("v1", legacy: true, community: "public")));
        Assert.Throws<SnmpException>(() => SnmpClient.Validate(Target("v3")));
        Assert.Throws<SnmpException>(() => SnmpClient.Validate(Target("v3", user: "u", privacy: "privacy-only")));
    }

    [Fact]
    public void Counter_rates_handle_wrap_and_reset()
    {
        Assert.Equal(100, SnmpRates.Rate(1000, 2000, true, 10));
        Assert.Equal(20, SnmpRates.Rate(uint.MaxValue - 99, 100, false, 10));
        Assert.Null(SnmpRates.Rate(5000, 100, true, 10));
        Assert.Null(SnmpRates.Rate(null, 100, true, 10));
    }

    [Fact]
    public void Utilisation_is_derived_from_successive_snapshots_but_not_across_a_reboot()
    {
        SnmpSnapshot Snapshot(int second, double uptime, ulong octets) => new(DateTimeOffset.UnixEpoch.AddSeconds(second), null, null, uptime,
            [new SnmpInterface("eth0", true, 8_000_000, octets, octets, 0, 0, true)], null, []);

        var samples = SnmpRates.ToSamples(Snapshot(10, 110, 2_000_000), Snapshot(0, 100, 1_000_000));
        Assert.Equal(100_000, samples.Single(s => s.Metric == M.SnmpIfRxBps).Value);
        Assert.Equal(10, samples.Single(s => s.Metric == M.SnmpIfUtilization).Value);
        Assert.DoesNotContain(SnmpRates.ToSamples(Snapshot(10, 5, 10), Snapshot(0, 100, 1)), s => s.Metric == M.SnmpIfRxBps);
    }

    [Fact]
    public async Task An_unreachable_device_gives_a_diagnostic_not_data()
    {
        var target = new SnmpTarget("127.0.0.1", 9, "v2c", true, null, null, null, null, null, "public", 300, 0);
        var error = await Assert.ThrowsAsync<SnmpException>(() => new SnmpClient().ReadAsync(target, default));
        Assert.Contains("SNMP request failed", error.Message);
    }
}

public class VSphereAdapterTests
{
    private sealed class FakeHandler(Func<string, (HttpStatusCode, string)> respond) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            Requests.Add(body);
            var (status, xml) = respond(body);
            return new HttpResponseMessage(status) { Content = new StringContent(xml) };
        }
    }

    private static string Envelope(string inner) =>
        $"<soapenv:Envelope xmlns:soapenv=\"http://schemas.xmlsoap.org/soap/envelope/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"><soapenv:Body>{inner}</soapenv:Body></soapenv:Envelope>";

    private static string Prop(string name, string value) => $"<propSet><name>{name}</name><val>{value}</val></propSet>";

    private static (HttpStatusCode, string) Respond(string request)
    {
        const string ns = "xmlns=\"urn:vim25\"";
        if (request.Contains("RetrieveServiceContent"))
            return (HttpStatusCode.OK, Envelope($"<RetrieveServiceContentResponse {ns}><returnval><rootFolder>g</rootFolder><propertyCollector>pc</propertyCollector><viewManager>vm</viewManager><sessionManager>sm</sessionManager><about><fullName>Fake ESXi 8</fullName></about></returnval></RetrieveServiceContentResponse>"));
        if (request.Contains("CreateContainerView"))
            return (HttpStatusCode.OK, Envelope($"<CreateContainerViewResponse {ns}><returnval>{(request.Contains("HostSystem") ? "view-host" : "view-vm")}</returnval></CreateContainerViewResponse>"));
        if (request.Contains("RetrievePropertiesEx"))
        {
            var objects = request.Contains("view-host")
                ? "<objects><obj>host-1</obj>" + Prop("summary.hardware.numCpuThreads", "16") + Prop("summary.hardware.numCpuCores", "8")
                  + Prop("summary.hardware.cpuMhz", "2000") + Prop("summary.hardware.memorySize", "68719476736")
                  + Prop("summary.quickStats.overallCpuUsage", "4000") + Prop("summary.quickStats.overallMemoryUsage", "32768") + "</objects>"
                : "<objects><obj>vm-1</obj>" + Prop("name", "web01") + Prop("runtime.powerState", "poweredOn") + Prop("runtime.maxCpuUsage", "4000")
                  + Prop("summary.config.numCpu", "2") + Prop("summary.config.memorySizeMB", "4096")
                  + Prop("summary.quickStats.overallCpuUsage", "1000") + Prop("summary.quickStats.guestMemoryUsage", "1024")
                  + Prop("summary.quickStats.uptimeSeconds", "3600") + Prop("guest.toolsRunningStatus", "guestToolsRunning")
                  + Prop("config.hardware.device", "<VirtualDevice xsi:type=\"VirtualDisk\"><capacityInBytes>1000</capacityInBytes></VirtualDevice><VirtualDevice xsi:type=\"VirtualDisk\"><capacityInKB>2</capacityInKB></VirtualDevice>")
                  + "</objects><objects><obj>vm-2</obj>" + Prop("name", "off01") + Prop("runtime.powerState", "poweredOff") + Prop("summary.config.numCpu", "4") + "</objects>";
            return (HttpStatusCode.OK, Envelope($"<RetrievePropertiesExResponse {ns}><returnval>{objects}</returnval></RetrievePropertiesExResponse>"));
        }
        return (HttpStatusCode.OK, Envelope($"<Response {ns}/>"));
    }

    private static readonly HypervisorConnection Connection = new("lab", "https://esxi.example", "reader", "p<&>w", null);

    [Fact]
    public async Task Reads_hosts_and_vms_separating_allocation_from_consumption()
    {
        var handler = new FakeHandler(Respond);
        var result = await new VSphereProvider(_ => handler).CollectAsync(Connection, default);

        Assert.True(result.Connected, result.Diagnostic);
        Assert.Equal(25, result.HostCpuUsagePercent);
        Assert.Equal(50, result.HostMemoryUsagePercent);
        var on = result.VirtualMachines.Single(v => v.Name == "web01");
        Assert.Equal((2, 4096L * 1024 * 1024), (on.AllocatedVcpu!.Value, on.AllocatedMemoryBytes!.Value));
        Assert.Equal(25, on.CpuUsagePercent);
        Assert.Equal(1024L * 1024 * 1024, on.GuestMemoryUsedBytes);
        Assert.Equal(3048, on.VirtualDiskCapacityBytes);
        Assert.Null(on.NetworkBytesPerSec);
        Assert.Contains(on.Unavailable, u => u.Metric == M.VmNetBps);

        var off = result.VirtualMachines.Single(v => v.Name == "off01");
        Assert.Null(off.CpuUsagePercent);
        Assert.Null(off.GuestMemoryUsedBytes);
        Assert.Null(off.AllocatedMemoryBytes);
        var samples = HypervisorSamples.From(result, DateTimeOffset.UtcNow);
        Assert.DoesNotContain(samples, s => s.Metric == M.VmCpuUsage && s.Dimensions!["vm"] == "off01");
        Assert.Equal(0, samples.Single(s => s.Metric == M.VmUp && s.Dimensions!["vm"] == "off01").Value);
    }

    [Fact]
    public async Task Only_read_operations_are_ever_sent_and_the_session_is_closed()
    {
        var handler = new FakeHandler(Respond);
        await new VSphereProvider(_ => handler).CollectAsync(Connection, default);
        var operations = handler.Requests.Select(r => System.Xml.Linq.XDocument.Parse(r).Descendants().First(e => e.Name.LocalName == "Body").Elements().First().Name.LocalName).ToHashSet();
        Assert.Subset(new HashSet<string> { "RetrieveServiceContent", "Login", "CreateContainerView", "RetrievePropertiesEx", "ContinueRetrievePropertiesEx", "Logout" }, operations);
        Assert.Contains("Logout", operations);
    }

    [Fact]
    public async Task A_login_fault_is_reported_as_a_connection_failure_without_the_password()
    {
        var handler = new FakeHandler(r => r.Contains("<Login")
            ? (HttpStatusCode.InternalServerError, Envelope("<soapenv:Fault><faultstring>Cannot complete login due to an incorrect user name or password.</faultstring></soapenv:Fault>"))
            : Respond(r));
        var result = await new VSphereProvider(_ => handler).CollectAsync(Connection, default);
        Assert.False(result.Connected);
        Assert.Contains("incorrect user name", result.Diagnostic);
        Assert.DoesNotContain(Connection.Password, result.Diagnostic);
        Assert.Empty(result.VirtualMachines);
    }

    [Fact]
    public async Task Network_failures_and_non_soap_replies_are_diagnosed()
    {
        var down = await new VSphereProvider(_ => new FakeHandler(_ => throw new HttpRequestException("No route to host"))).CollectAsync(Connection, default);
        Assert.Equal((false, "No route to host"), (down.Connected, down.Diagnostic));
        var html = await new VSphereProvider(_ => new FakeHandler(_ => (HttpStatusCode.OK, "not xml"))).CollectAsync(Connection, default);
        Assert.Contains("Unexpected response", html.Diagnostic);
    }
}
