using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NexusWatch.Contracts;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Tests;

/// <summary>
/// Pins the externally visible behaviour of the API so that internal restructuring cannot change it unnoticed.
/// If a change is intentional, run with UPDATE_SNAPSHOTS=1 and review the diff of the files in snapshots/.
/// It uses its own database because the recorded responses must not include data from other tests.
/// </summary>
public sealed partial class ApiContractTests(ServerFixture server) : IClassFixture<ServerFixture>
{
    [Fact]
    public void Routes_keep_their_authorization_and_rate_limits()
    {
        server.CreateClient(); // starts the host so that the endpoints are mapped
        var lines = server.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().Select(e =>
        {
            var methods = e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
            var policies = e.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy ?? "(signed in)").Distinct().Order();
            var limit = e.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
            var anonymous = e.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            return $"{string.Join(",", methods)} {e.RoutePattern.RawText} auth=[{string.Join(",", policies)}] anonymous={anonymous} limit={limit}";
        }).Order(StringComparer.Ordinal);
        Verify("routes.txt", string.Join('\n', lines) + "\n");
    }

    [Fact]
    public async Task Responses_stay_the_same_for_a_fixed_scenario()
    {
        var log = new List<string>();
        var admin = await server.SignInAsync();

        async Task<JsonElement> CallAsync(HttpMethod method, string url, object? body = null)
        {
            var response = await admin.SendAsync(method, url, body);
            var text = await response.Content.ReadAsStringAsync();
            log.Add($"## {method} {Scrub(url)} -> {(int)response.StatusCode}\n{Canonical(text)}");
            return text.StartsWith('{') || text.StartsWith('[') ? JsonDocument.Parse(text).RootElement.Clone() : default;
        }
        static Guid IdOf(JsonElement e) => e.GetProperty("id").GetGuid();

        var group = IdOf(await CallAsync(HttpMethod.Post, "/api/v1/groups", new { name = "core", description = "Core" }));
        await CallAsync(HttpMethod.Post, "/api/v1/groups", new { name = "core" });
        var device = IdOf(await CallAsync(HttpMethod.Post, "/api/v1/devices",
            new { name = "switch01", type = "NetworkDevice", environment = "prod", groupId = group, tags = new[] { "edge", " edge ", "lab" }, enabled = true }));
        await CallAsync(HttpMethod.Post, "/api/v1/devices", new { name = "bad", type = "Server", groupId = Guid.NewGuid(), enabled = true });
        await CallAsync(HttpMethod.Put, $"/api/v1/devices/{device}",
            new { name = "switch01", type = "NetworkDevice", environment = "prod", groupId = group, tags = new[] { "edge" }, enabled = true });

        var agent = await server.EnrollAsync("contract-host", "windows");
        await agent.HeartbeatAsync(
            new CollectorStatusDto("system", CollectorState.Ok, null, server.Clock.GetUtcNow(), server.Clock.GetUtcNow(), []),
            new CollectorStatusDto("iis", CollectorState.PermissionDenied, "no access password=hunter2", server.Clock.GetUtcNow(), null,
                [new UnavailableMetricDto("iis.site_up", CollectorState.PermissionDenied, "denied", "site")]));

        var at = server.Clock.GetUtcNow().AddSeconds(-5);
        MetricSampleDto Of(string metric, double value, params (string, string)[] dims) => MetricSampleDto.Of(metric, value, at, dims);
        await agent.SendBatchAsync(new MetricBatchRequest(
            [
                Of(M.CpuUsage, 97), Of(M.CpuCores, 8), Of(M.MemTotal, 1000), Of(M.MemUsed, 850), Of(M.MemUsage, 85),
                Of(M.DiskTotal, 500, ("disk", "C:")), Of(M.DiskUsed, 460, ("disk", "C:")), Of(M.DiskUsage, 92, ("disk", "C:")),
                Of(M.NetRxBps, 100, ("interface", "eth0")), Of(M.NetTxBps, 50, ("interface", "eth0")),
                Of(M.ServiceUp, 0, ("service", "W3SVC")), Of(M.IisSiteUp, 1, ("site", "Default")),
                Of(M.IisLogRequests, 20, ("site", "Default")), Of(M.IisLog5xx, 3, ("site", "Default")),
                Of(M.IisLogResponseAvg, 12, ("site", "Default")), Of(M.IisLogResponseP95, 40, ("site", "Default")),
            ],
            new InventoryDto
            {
                CollectedAt = at,
                System = new SystemInfoDto("contract-host", "Windows Server", "10.0", "x64", 8, 3000, "cpu", 1000, ["10.0.0.9"]),
                Disks = [new DiskDto("C:","fixed", "NTFS", "OS", 500, 40, "Healthy", "from test", "model", "SSD")],
                NetworkInterfaces = [new NetworkInterfaceDto("eth0", "nic", "Up", 1_000_000_000, "00:11", ["10.0.0.9"])],
                Processes = [new ProcessDto(4, "System", 1.5, 2048, 10)],
                Services =
                [
                    new ServiceDto("W3SVC", "Web", ServiceState.Stopped, "Auto", null),
                    new ServiceDto("Spooler", "Print", ServiceState.Running, "Auto", null),
                ],
                Iis = new IisInventoryDto(true, "Running",
                    [new IisSiteDto("Default", 1, "Started", [new IisBindingDto("http", "*:80:")], "DefaultAppPool")],
                    [new IisAppPoolDto("DefaultAppPool", "Started", "ApplicationPoolIdentity", null, "v4.0", "Integrated",
                        [new IisWorkerDto(100, 2048, 1.0)])]),
                Hypervisors =
                [
                    new HypervisorDto("hyperv", "local", true, null, 10, 20, 16, 64000, "10.0",
                        [new VirtualMachineDto("vm-1", "web-vm", "poweredOn", 4, 8000, 5, null, 4000, 100000, null, 60,
                            [new UnavailableMetricDto("vm.network", CollectorState.Unsupported, "not collected", null)])]),
                ],
                Events = [new DeviceEventDto("k1", "System", "Error", "failed password=hunter2", at, 7)],
            }));

        await CallAsync(HttpMethod.Put, "/api/v1/services/watch", new { deviceId = agent.DeviceId, name = "W3SVC", watched = true });
        await CallAsync(HttpMethod.Put, "/api/v1/services/watch", new { deviceId = agent.DeviceId, name = "missing", watched = true });

        // Port 1 on loopback is closed, so the result of the check is the same on every run.
        object Probe(string name, bool enabled = true) => new
        {
            deviceId = device, name, type = "Tcp", target = "127.0.0.1", port = 1, intervalSeconds = 60, timeoutMs = 500, retries = 0, enabled,
        };
        var probe = IdOf(await CallAsync(HttpMethod.Post, "/api/v1/network/probes", Probe("closed-port")));
        await CallAsync(HttpMethod.Post, "/api/v1/network/probes", Probe("closed-port"));
        await admin.PostAsync($"/api/v1/network/probes/{probe}/run");

        object Snmp(string address, string? secret) => new
        {
            address, port = 161, version = "v3", allowLegacyV2c = false, username = "monitor", authProtocol = "SHA256", authPassword = secret,
            intervalSeconds = 60, timeoutMs = 1000, retries = 0, enabled = true,
        };
        await CallAsync(HttpMethod.Put, $"/api/v1/network/devices/{device}/snmp", Snmp("10.0.0.2", null));
        await CallAsync(HttpMethod.Put, $"/api/v1/network/devices/{device}/snmp", Snmp("10.0.0.2", "snmp-secret-1"));
        await CallAsync(HttpMethod.Put, $"/api/v1/network/devices/{device}/snmp", Snmp("10.0.0.3", null));

        object Connection(string endpoint, string? password) => new
        {
            deviceId = device, name = "vcenter", endpoint, username = "reader", password, intervalSeconds = 60, enabled = true,
        };
        await CallAsync(HttpMethod.Post, "/api/v1/hypervisors", Connection("https://vc.test.local", null));
        var hypervisor = IdOf(await CallAsync(HttpMethod.Post, "/api/v1/hypervisors", Connection("https://vc.test.local", "vc-secret-1")));
        await CallAsync(HttpMethod.Post, "/api/v1/hypervisors", Connection("https://vc.test.local", "vc-secret-1"));
        await CallAsync(HttpMethod.Put, $"/api/v1/hypervisors/{hypervisor}", Connection("https://other.test.local", null));

        var channel = IdOf(await CallAsync(HttpMethod.Post, "/api/v1/notification-channels",
            new { name = "mail", type = "Email", enabled = true, target = "ops@test.local", minimumSeverity = "Warning", sendRecovery = true, maxPerHour = 10 }));
        await CallAsync(HttpMethod.Post, $"/api/v1/notification-channels/{channel}/test");
        var rule = IdOf(await CallAsync(HttpMethod.Post, "/api/v1/alert-rules",
            new { name = "custom", metric = M.CpuUsage, @operator = "GreaterThan", warningThreshold = 50, forSeconds = 0, cooldownSeconds = 60, enabled = true }));

        await server.EvaluateAsync();
        server.Clock.Offset += TimeSpan.FromSeconds(20);
        await server.InScopeAsync(s => s.GetRequiredService<NotificationService>().DispatchAsync(default));
        await server.InScopeAsync(s => s.GetRequiredService<DataMaintenanceService>().RollupAsync(default));

        var open = (await admin.GetAsync("/api/v1/alerts?open=true&pageSize=100")).GetProperty("items").EnumerateArray()
            .ToDictionary(a => a.GetProperty("ruleName").GetString()!, a => a.GetProperty("id").GetGuid());
        await CallAsync(HttpMethod.Post, $"/api/v1/alerts/{open["custom"]}/acknowledge", new { note = "on it" });
        await CallAsync(HttpMethod.Post, $"/api/v1/alerts/{open["Endpoint check failed"]}/suppress", new { minutes = 30 });
        await CallAsync(HttpMethod.Post, $"/api/v1/alerts/{open["Disk utilization"]}/resolve");
        await CallAsync(HttpMethod.Post, $"/api/v1/alerts/{open["Disk utilization"]}/resolve");
        await CallAsync(HttpMethod.Get, $"/api/v1/alerts/{open["custom"]}");

        await CallAsync(HttpMethod.Post, "/api/v1/topology/relationships", new { sourceDeviceId = device, targetDeviceId = agent.DeviceId, kind = "connected_to" });
        await CallAsync(HttpMethod.Post, "/api/v1/topology/relationships", new { sourceDeviceId = device, targetDeviceId = device, kind = "connected_to" });
        await CallAsync(HttpMethod.Put, "/api/v1/settings", new { staleDataSeconds = 600 });
        await CallAsync(HttpMethod.Put, "/api/v1/settings", new { staleDataSeconds = 1 });
        await CallAsync(HttpMethod.Put, "/api/v1/settings", new { nope = 1 });
        await CallAsync(HttpMethod.Put, "/api/v1/dashboard-layout", new { order = new[] { "top" } });

        string[] reads =
        [
            "/api/v1/auth/me", "/api/v1/users", "/api/v1/devices", "/api/v1/devices?search=switch&sort=status&descending=true&tag=edge",
            "/api/v1/devices/facets", $"/api/v1/devices/{agent.DeviceId}", $"/api/v1/devices/{agent.DeviceId}/processes", "/api/v1/groups",
            "/api/v1/events", "/api/v1/agents", "/api/v1/agents/enrollment-tokens", "/api/v1/alerts?pageSize=100", "/api/v1/alert-rules",
            "/api/v1/notification-channels", "/api/v1/iis/hosts", "/api/v1/iis/websites", "/api/v1/iis/application-pools",
            "/api/v1/iis/statistics", "/api/v1/vms", "/api/v1/vms?search=web", "/api/v1/hypervisors", "/api/v1/network/interfaces",
            "/api/v1/network/devices", "/api/v1/network/probes", "/api/v1/services", "/api/v1/services?watched=true&search=web",
            "/api/v1/metrics/definitions", $"/api/v1/metrics/latest?deviceId={agent.DeviceId}",
            $"/api/v1/metrics?deviceId={agent.DeviceId}&pageSize=200", $"/api/v1/metrics/history?deviceId={agent.DeviceId}&metric={M.CpuUsage}&range=1h",
            $"/api/v1/metrics/history?deviceId={agent.DeviceId}&metric={M.CpuUsage}&range=bad", "/api/v1/overview",
            $"/api/v1/overview?environment=prod&groupId={group}", $"/api/v1/analytics/availability?metric={M.ProbeUp}",
            $"/api/v1/analytics/availability?metric={M.ServiceUp}&range=30d", $"/api/v1/analytics/availability?metric={M.CpuUsage}",
            "/api/v1/analytics/alert-frequency", "/api/v1/capacity/disks", "/api/v1/capacity/resources", "/api/v1/capacity/virtualization",
            "/api/v1/topology", "/api/v1/settings", "/api/v1/dashboard-layout",
        ];
        foreach (var url in reads) await CallAsync(HttpMethod.Get, url);

        // Removing the source of a series must close its alerts.
        await CallAsync(HttpMethod.Put, "/api/v1/services/watch", new { deviceId = agent.DeviceId, name = "W3SVC", watched = false });
        await CallAsync(HttpMethod.Put, $"/api/v1/network/probes/{probe}", Probe("closed-port", enabled: false));
        await CallAsync(HttpMethod.Delete, $"/api/v1/network/probes/{probe}");
        await CallAsync(HttpMethod.Delete, $"/api/v1/network/devices/{device}/snmp");
        await CallAsync(HttpMethod.Delete, $"/api/v1/hypervisors/{hypervisor}");
        await CallAsync(HttpMethod.Delete, $"/api/v1/alert-rules/{rule}");
        await CallAsync(HttpMethod.Delete, $"/api/v1/notification-channels/{channel}");
        await CallAsync(HttpMethod.Delete, $"/api/v1/groups/{group}");
        await server.EvaluateAsync();
        await CallAsync(HttpMethod.Get, "/api/v1/alerts?pageSize=100");
        await CallAsync(HttpMethod.Get, $"/api/v1/metrics/latest?deviceId={agent.DeviceId}");

        // Every validated endpoint must still reject an empty body.
        string[] validated =
        [
            "POST /api/v1/devices", $"PUT /api/v1/devices/{device}", "POST /api/v1/groups", "POST /api/v1/users", "PUT /api/v1/users/x",
            "POST /api/v1/alert-rules", $"PUT /api/v1/alert-rules/{rule}", "POST /api/v1/notification-channels",
            $"PUT /api/v1/notification-channels/{channel}", "POST /api/v1/hypervisors", $"PUT /api/v1/hypervisors/{hypervisor}",
            $"PUT /api/v1/network/devices/{device}/snmp", "POST /api/v1/network/probes", $"PUT /api/v1/network/probes/{probe}",
        ];
        foreach (var entry in validated)
        {
            var parts = entry.Split(' ');
            await CallAsync(HttpMethod.Parse(parts[0]), parts[1], new { });
        }
        await CallAsync(HttpMethod.Get, "/api/v1/audit-logs?pageSize=200");

        Assert.Equal(HttpStatusCode.NotFound, await admin.StatusAsync(HttpMethod.Get, "/api/v1/does-not-exist"));
        Verify("responses.txt", string.Join("\n", log) + "\n");
    }

    /// <summary>Removes values that differ between runs. Arrays are sorted because ties are broken by random ids.</summary>
    private static string Canonical(string text)
    {
        if (!text.StartsWith('{') && !text.StartsWith('[')) return Scrub(text);
        static JsonNode? Walk(JsonNode? node, string name)
        {
            switch (node)
            {
                case JsonObject o:
                    var copy = new JsonObject();
                    foreach (var (key, value) in o) copy[key] = Walk(value?.DeepClone(), key);
                    return copy;
                case JsonArray a:
                    return new JsonArray([.. a.Select(i => Walk(i?.DeepClone(), name)).OrderBy(i => i?.ToJsonString(), StringComparer.Ordinal)]);
                case JsonValue v when v.GetValueKind() == JsonValueKind.String:
                    return name is "token" or "traceId" ? "<random>" : Scrub(v.GetValue<string>());
                case JsonValue when name is "lastResponseMs":
                    return "<timing>";
                default:
                    return node;
            }
        }
        return Walk(JsonNode.Parse(text), "")?.ToJsonString() ?? "null";
    }

    private static string Scrub(string value) => Time().Replace(Id().Replace(value, "<id>"), "<time>");

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex Id();

    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})?")]
    private static partial Regex Time();

    private static void Verify(string name, string actual, [CallerFilePath] string source = "")
    {
        var path = Path.Combine(Path.GetDirectoryName(source)!, "snapshots", name);
        if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual);
            return;
        }
        Assert.True(File.Exists(path), $"Missing snapshot {path}. Create it with UPDATE_SNAPSHOTS=1.");
        var expected = File.ReadAllText(path).ReplaceLineEndings("\n");
        if (expected == actual) return;
        File.WriteAllText(path + ".actual", actual);
        Assert.Fail($"{name} changed. Compare it with {name}.actual.");
    }
}
