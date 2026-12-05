using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using NexusWatch.Contracts;

namespace NexusWatch.Monitoring;

public sealed record HypervisorConnection(string Name, string Endpoint, string Username, string Password, string? CertificateThumbprint);

/// <summary>A server-polled virtualization provider. Implementations must be read-only. Proxmox can be added here.</summary>
public interface IHypervisorProvider
{
    string Provider { get; }
    Task<HypervisorDto> CollectAsync(HypervisorConnection connection, CancellationToken cancellationToken);
}

/// <summary>
/// vCenter / ESXi via the VIM SOAP API (available on both, unlike the vCenter-only REST API).
/// Only Login, Logout, view creation and property retrieval are called.
/// </summary>
public sealed class VSphereProvider(Func<HypervisorConnection, HttpMessageHandler>? handlerFactory = null) : IHypervisorProvider
{
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Vim = "urn:vim25";
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    private static readonly string[] VmProperties =
    [
        "name", "runtime.powerState", "runtime.maxCpuUsage", "summary.config.numCpu", "summary.config.memorySizeMB",
        "summary.quickStats.overallCpuUsage", "summary.quickStats.guestMemoryUsage", "summary.quickStats.uptimeSeconds",
        "guest.toolsRunningStatus", "config.hardware.device",
    ];

    private static readonly string[] HostProperties =
    [
        "name", "summary.hardware.numCpuThreads", "summary.hardware.numCpuCores", "summary.hardware.cpuMhz",
        "summary.hardware.memorySize", "summary.quickStats.overallCpuUsage", "summary.quickStats.overallMemoryUsage",
    ];

    public string Provider => "vsphere";

    public async Task<HypervisorDto> CollectAsync(HypervisorConnection connection, CancellationToken ct)
    {
        try
        {
            return await ReadAsync(connection, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new HypervisorDto(Provider, connection.Name, false, Diagnose(ex), null, null, null, null, null, []);
        }
    }

    private static string Diagnose(Exception ex) => ex switch
    {
        OperationCanceledException => "Connection timed out.",
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } =>
            "TLS validation failed. Install a trusted certificate or pin the endpoint certificate SHA-256 thumbprint.",
        _ => ex.GetBaseException().Message,
    };

    private static HttpMessageHandler DefaultHandler(HypervisorConnection connection)
    {
        // No redirects: a 307 would repeat the login, password included, against a host nobody configured.
        var handler = new SocketsHttpHandler
        {
            CookieContainer = new CookieContainer(), UseProxy = false, AllowAutoRedirect = false,
            ConnectCallback = async (context, token) => new NetworkStream(
                await ProbeRunner.ConnectAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, token), ownsSocket: true),
        };
        var pinned = connection.CertificateThumbprint?.Replace(":", "").Trim();
        if (!string.IsNullOrEmpty(pinned))
        {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
                errors == SslPolicyErrors.None ||
                (certificate is not null && certificate.GetCertHashString(HashAlgorithmName.SHA256).Equals(pinned, StringComparison.OrdinalIgnoreCase));
        }
        return handler;
    }

    private async Task<HypervisorDto> ReadAsync(HypervisorConnection connection, CancellationToken ct)
    {
        var uri = new Uri(connection.Endpoint.TrimEnd('/').EndsWith("/sdk") ? connection.Endpoint : connection.Endpoint.TrimEnd('/') + "/sdk");
        using var client = new HttpClient((handlerFactory ?? DefaultHandler)(connection)) { Timeout = TimeSpan.FromSeconds(30) };

        async Task<XElement> CallAsync(XElement body)
        {
            var envelope = new XElement(Soap + "Envelope",
                new XAttribute(XNamespace.Xmlns + "xsi", Xsi), new XElement(Soap + "Body", body));
            using var content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml");
            using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = content };
            request.Headers.Add("SOAPAction", "urn:vim25/6.7");
            using var response = await client.SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            if (!text.TrimStart().StartsWith('<'))
                throw new InvalidOperationException($"Unexpected response from vSphere endpoint (HTTP {(int)response.StatusCode}).");
            var document = XDocument.Parse(text);
            var fault = document.Descendants(Soap + "Fault").FirstOrDefault();
            if (fault is not null)
                throw new SecurityException($"vSphere fault: {fault.Element("faultstring")?.Value}");
            response.EnsureSuccessStatusCode();
            return document.Descendants(Soap + "Body").First().Elements().First();
        }

        static XElement Ref(string name, string type, string value) => new(Vim + name, new XAttribute("type", type), value);

        var service = (await CallAsync(new XElement(Vim + "RetrieveServiceContent", Ref("_this", "ServiceInstance", "ServiceInstance"))))
            .Element(Vim + "returnval")!;
        string Content(string name) => service.Element(Vim + name)!.Value;
        var session = Content("sessionManager");

        await CallAsync(new XElement(Vim + "Login", Ref("_this", "SessionManager", session),
            new XElement(Vim + "userName", connection.Username), new XElement(Vim + "password", connection.Password)));
        try
        {
            async Task<List<(string Id, Dictionary<string, XElement> Properties)>> RetrieveAsync(string type, string[] paths)
            {
                var view = (await CallAsync(new XElement(Vim + "CreateContainerView",
                    Ref("_this", "ViewManager", Content("viewManager")), Ref("container", "Folder", Content("rootFolder")),
                    new XElement(Vim + "type", type), new XElement(Vim + "recursive", "true")))).Element(Vim + "returnval")!.Value;

                var spec = new XElement(Vim + "specSet",
                    new XElement(Vim + "propSet", new XElement(Vim + "type", type), paths.Select(p => new XElement(Vim + "pathSet", p))),
                    new XElement(Vim + "objectSet", Ref("obj", "ContainerView", view), new XElement(Vim + "skip", "true"),
                        new XElement(Vim + "selectSet", new XAttribute(Xsi + "type", "TraversalSpec"),
                            new XElement(Vim + "name", "view"), new XElement(Vim + "type", "ContainerView"),
                            new XElement(Vim + "path", "view"), new XElement(Vim + "skip", "false"))));

                var collector = Content("propertyCollector");
                var reply = await CallAsync(new XElement(Vim + "RetrievePropertiesEx",
                    Ref("_this", "PropertyCollector", collector), spec, new XElement(Vim + "options")));
                var objects = new List<(string, Dictionary<string, XElement>)>();
                while (reply.Element(Vim + "returnval") is { } result)
                {
                    foreach (var item in result.Elements(Vim + "objects"))
                    {
                        var properties = item.Elements(Vim + "propSet")
                            .ToDictionary(p => p.Element(Vim + "name")!.Value, p => p.Element(Vim + "val")!);
                        objects.Add((item.Element(Vim + "obj")!.Value, properties));
                    }
                    if (result.Element(Vim + "token")?.Value is not { Length: > 0 } token) break;
                    reply = await CallAsync(new XElement(Vim + "ContinueRetrievePropertiesEx",
                        Ref("_this", "PropertyCollector", collector), new XElement(Vim + "token", token)));
                }
                return objects;
            }

            var hosts = await RetrieveAsync("HostSystem", HostProperties);
            var vms = await RetrieveAsync("VirtualMachine", VmProperties);
            var about = service.Element(Vim + "about")?.Element(Vim + "fullName")?.Value;
            return BuildResult(connection.Name, about, hosts.Select(h => h.Properties).ToList(), vms);
        }
        finally
        {
            try { await CallAsync(new XElement(Vim + "Logout", Ref("_this", "SessionManager", session))); }
            catch (Exception) when (!ct.IsCancellationRequested) { /* the session expires server-side */ }
        }
    }

    private static double? Number(Dictionary<string, XElement> p, string key) =>
        p.TryGetValue(key, out var v) && double.TryParse(v.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;

    private HypervisorDto BuildResult(string name, string? version, List<Dictionary<string, XElement>> hosts,
        List<(string Id, Dictionary<string, XElement> Properties)> vms)
    {
        // Host figures are totals across every host the endpoint exposes, kept separate from guest figures.
        double? Sum(Func<Dictionary<string, XElement>, double?> select) =>
            hosts.Count > 0 && hosts.All(h => select(h) is not null) ? hosts.Sum(h => select(h)!.Value) : null;

        var cpuUsed = Sum(h => Number(h, "summary.quickStats.overallCpuUsage"));
        var cpuTotal = Sum(h => Number(h, "summary.hardware.cpuMhz") * Number(h, "summary.hardware.numCpuCores"));
        var memUsed = Sum(h => Number(h, "summary.quickStats.overallMemoryUsage") * 1024 * 1024);
        var memTotal = Sum(h => Number(h, "summary.hardware.memorySize"));

        var machines = new List<VirtualMachineDto>();
        foreach (var (id, p) in vms)
        {
            var power = p.GetValueOrDefault("runtime.powerState")?.Value ?? "unknown";
            var on = power == "poweredOn";
            var tools = p.GetValueOrDefault("guest.toolsRunningStatus")?.Value == "guestToolsRunning";
            var unavailable = new List<UnavailableMetricDto>();

            var cpuMhz = on ? Number(p, "summary.quickStats.overallCpuUsage") : null;
            var maxMhz = Number(p, "runtime.maxCpuUsage");
            double? cpuPercent = cpuMhz is { } used && maxMhz is > 0 ? Math.Min(100, used * 100 / maxMhz.Value) : null;
            if (cpuPercent is null)
                unavailable.Add(new(M.VmCpuUsage, CollectorState.Unsupported, on ? "vSphere returned no CPU statistics." : "VM is not powered on."));

            var guestMb = on && tools ? Number(p, "summary.quickStats.guestMemoryUsage") : null;
            if (guestMb is null)
                unavailable.Add(new(M.VmMemUsed, CollectorState.Unsupported, on ? "VMware Tools is not running in the guest." : "VM is not powered on."));

            var disks = p.GetValueOrDefault("config.hardware.device")?.Elements()
                .Where(d => (d.Attribute(Xsi + "type")?.Value ?? "").EndsWith("VirtualDisk", StringComparison.Ordinal))
                .Select(d => long.TryParse(d.Element(Vim + "capacityInBytes")?.Value, out var b) ? b
                    : long.TryParse(d.Element(Vim + "capacityInKB")?.Value, out var kb) ? kb * 1024 : 0)
                .ToList();
            long? capacity = disks is { Count: > 0 } ? disks.Sum() : null;
            if (capacity is null)
                unavailable.Add(new(M.VmDiskCapacity, CollectorState.Unsupported, "No virtual disk information was returned."));
            unavailable.Add(new(M.VmNetBps, CollectorState.Unsupported, "The V1 vSphere adapter does not query performance counters for network throughput."));

            var vcpu = Number(p, "summary.config.numCpu");
            var memoryMb = Number(p, "summary.config.memorySizeMB");
            var uptime = on ? Number(p, "summary.quickStats.uptimeSeconds") : null;
            machines.Add(new VirtualMachineDto(id, p.GetValueOrDefault("name")?.Value ?? id, power,
                (int?)vcpu, (long?)(memoryMb * 1024 * 1024), cpuPercent, cpuMhz,
                (long?)(guestMb * 1024 * 1024), capacity, null, (long?)uptime, unavailable));
        }

        return new HypervisorDto(Provider, name, true, null,
            cpuUsed is { } cu && cpuTotal is > 0 ? Math.Min(100, cu * 100 / cpuTotal.Value) : null,
            memUsed is { } mu && memTotal is > 0 ? Math.Min(100, mu * 100 / memTotal.Value) : null,
            (int?)Sum(h => Number(h, "summary.hardware.numCpuThreads")), (long?)memTotal, version, machines);
    }
}

/// <summary>Metric samples derived from a hypervisor snapshot; unavailable values produce no sample.</summary>
public static class HypervisorSamples
{
    public static List<MetricSampleDto> From(HypervisorDto h, DateTimeOffset at)
    {
        var result = new CollectionResult();
        result.Add(M.HypervisorUp, h.Connected ? 1 : 0, at, ("hypervisor", h.Name));
        if (h.HostCpuUsagePercent is { } c) result.Add(M.HostCpuUsage, c, at, ("hypervisor", h.Name));
        if (h.HostMemoryUsagePercent is { } m) result.Add(M.HostMemUsage, m, at, ("hypervisor", h.Name));
        foreach (var vm in h.VirtualMachines)
        {
            var dims = new[] { ("vm", vm.Name), ("vm_id", vm.ExternalId) };
            void Add(string metric, double? value) { if (value is { } v) result.Add(metric, v, at, dims); }
            Add(M.VmUp, vm.PowerState is "poweredOn" or "Running" ? 1 : 0);
            Add(M.VmCpuUsage, vm.CpuUsagePercent);
            Add(M.VmCpuMhz, vm.CpuUsageMhz);
            Add(M.VmVcpu, vm.AllocatedVcpu);
            Add(M.VmMemAllocated, vm.AllocatedMemoryBytes);
            Add(M.VmMemUsed, vm.GuestMemoryUsedBytes);
            Add(M.VmMemUsage, vm is { GuestMemoryUsedBytes: { } used, AllocatedMemoryBytes: > 0 and var total }
                ? used * 100.0 / total : null);
            Add(M.VmDiskCapacity, vm.VirtualDiskCapacityBytes);
            Add(M.VmNetBps, vm.NetworkBytesPerSec);
            Add(M.VmUptime, vm.UptimeSeconds);
        }
        return result.Samples;
    }
}
