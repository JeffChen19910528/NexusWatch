using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DotNet.Testcontainers.Builders;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NexusWatch.Contracts;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Tests;

[Collection("server")]
public class HardeningTests(ServerFixture server)
{
    private static X509Certificate2 Certificate(string name)
    {
        using var key = RSA.Create(2048);
        return new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    [Fact]
    public async Task A_certificate_bound_agent_must_present_that_certificate()
    {
        var agent = await server.EnrollAsync("cert-bound");
        using var bound = Certificate("agent");
        using var other = Certificate("intruder");
        await server.DbAsync(db => db.Agents.Where(a => a.Id == agent.AgentId)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.CertificateThumbprint, bound.GetCertHashString(HashAlgorithmName.SHA256))));

        async Task<int> CallAsync(X509Certificate2? certificate) => (await server.Server.SendAsync(context =>
        {
            context.Request.Method = "POST";
            context.Request.Path = "/api/v1/agents/credentials/rotate";
            context.Request.Headers.Authorization = $"{AgentAuth.Scheme} {agent.AgentId}.{agent.Secret}";
            context.Connection.ClientCertificate = certificate;
        })).Response.StatusCode;

        Assert.Equal(401, await CallAsync(null));
        Assert.Equal(401, await CallAsync(other));
        Assert.Equal(200, await CallAsync(bound));
    }

    [Fact]
    public async Task Repeated_login_attempts_are_rate_limited()
    {
        await using var limited = server.WithWebHostBuilder(b => b.UseSetting("RateLimits:LoginPerMinute", "3"));
        var client = limited.CreateClient();
        var token = (await client.GetFromJsonAsync<Dictionary<string, string>>("/api/v1/auth/csrf"))!["token"];
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
                { Content = JsonContent.Create(new { email = "nobody@test.local", password = "x" }) };
            request.Headers.Add("X-CSRF-TOKEN", token);
            codes.Add((await client.SendAsync(request)).StatusCode);
        }
        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized,
            HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], codes);
    }

    [Fact]
    public async Task With_https_required_api_calls_over_http_are_refused_and_cookies_are_secure()
    {
        await using var secure = server.WithWebHostBuilder(b => b.UseSetting("Security:RequireHttps", "true"));
        var options = new WebApplicationFactoryClientOptions { AllowAutoRedirect = false };
        var plain = secure.CreateClient(options);
        var refused = await plain.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("HTTPS is required", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await plain.GetAsync("/servers")).StatusCode);

        options.BaseAddress = new Uri("https://localhost");
        var response = await secure.CreateClient(options).GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.Contains("secure", StringComparison.OrdinalIgnoreCase) && c.Contains("samesite=strict", StringComparison.OrdinalIgnoreCase));
    }
}

[Collection("server")]
public class ServerPollerTests(ServerFixture server)
{
    [Fact]
    public async Task A_configured_snmp_device_is_polled_stored_and_marked_online()
    {
        await using var image = new ImageFromDockerfileHolder();
        await image.Value.CreateAsync();
        await using var container = new ContainerBuilder(image.Value).WithPortBinding("161/udp", true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("NET-SNMP version")).Build();
        await container.StartAsync();

        var admin = await server.SignInAsync();
        var device = await admin.CreateDeviceAsync("snmp-polled");
        await admin.PutAsync($"/api/v1/network/devices/{device}/snmp", new
        {
            address = "127.0.0.1", port = (int)container.GetMappedPublicPort("161/udp"), version = "v3", allowLegacyV2c = false,
            username = "nwmonitor", authProtocol = "SHA256", authPassword = "auth-pass-123456", privacyProtocol = "AES",
            privacyPassword = "priv-pass-123456", intervalSeconds = 15, timeoutMs = 3000, retries = 2, enabled = true,
        });
        var monitor = server.Services.GetRequiredService<AgentlessMonitor>();
        await monitor.RunAsync(AgentlessCheckKind.Snmp, device, default);
        await Task.Delay(1100);
        await monitor.RunAsync(AgentlessCheckKind.Snmp, device, default);
        await server.EvaluateAsync();

        var row = (await admin.GetAsync("/api/v1/network/devices")).EnumerateArray().Single(n => n.GetProperty("deviceId").GetGuid() == device);
        Assert.True(row.GetProperty("reachable").GetBoolean(), row.GetRawText());
        Assert.True((await admin.GetAsync($"/api/v1/network/interfaces?deviceId={device}")).GetProperty("total").GetInt32() > 0);
        var metrics = await server.DbAsync(db => db.LatestMetrics.Where(l => l.DeviceId == device).Select(l => l.Metric).Distinct().ToListAsync());
        Assert.Contains(M.SnmpUp, metrics);
        Assert.Contains(M.SnmpIfRxBps, metrics);
        Assert.Equal("Online", (await admin.GetAsync($"/api/v1/devices/{device}")).GetProperty("device").GetProperty("status").GetString());
    }

    private sealed class ImageFromDockerfileHolder : IAsyncDisposable
    {
        public DotNet.Testcontainers.Images.IFutureDockerImage Value { get; } = new ImageFromDockerfileBuilder()
            .WithDockerfileDirectory(Path.Combine(AppContext.BaseDirectory, "fixtures", "snmpd")).WithDockerfile("Dockerfile").WithCleanUp(false).Build();
        public ValueTask DisposeAsync() => Value.DisposeAsync();
    }

    [Fact]
    public async Task A_vsphere_connection_is_polled_into_inventory_metrics_and_capacity_views()
    {
        await using var container = new ContainerBuilder("vmware/vcsim:latest").WithCommand("-l", "0.0.0.0:8989").WithPortBinding(8989, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("export GOVC_URL")).Build();
        await container.StartAsync();
        var port = container.GetMappedPublicPort(8989);

        string? thumbprint = null;
        using (var tcp = new System.Net.Sockets.TcpClient())
        {
            await tcp.ConnectAsync("localhost", port);
            await using var tls = new System.Net.Security.SslStream(tcp.GetStream(), false, (_, certificate, _, _) =>
            {
                thumbprint = certificate!.GetCertHashString(HashAlgorithmName.SHA256);
                return true;
            });
            await tls.AuthenticateAsClientAsync("localhost");
        }

        var admin = await server.SignInAsync();
        var device = await admin.CreateDeviceAsync("vcsim-polled");
        var id = (await admin.PostAsync("/api/v1/hypervisors", new
        {
            deviceId = device, name = "vcsim", endpoint = $"https://localhost:{port}", username = "user", password = "pass",
            certificateThumbprint = thumbprint, intervalSeconds = 60, enabled = true,
        })).GetProperty("id").GetGuid();
        await server.Services.GetRequiredService<AgentlessMonitor>().RunAsync(AgentlessCheckKind.Hypervisor, id, default);

        var hypervisor = (await admin.GetAsync("/api/v1/hypervisors")).EnumerateArray().Single(h => h.GetProperty("id").GetGuid() == id);
        Assert.True(hypervisor.GetProperty("connected").GetBoolean(), hypervisor.GetRawText());
        var vms = await admin.GetAsync($"/api/v1/vms?hypervisorId={id}");
        Assert.True(vms.GetProperty("total").GetInt32() > 0);
        Assert.True(await server.DbAsync(db => db.LatestMetrics.AnyAsync(l => l.DeviceId == device && l.Metric == M.VmUp)));
        var capacity = (await admin.GetAsync("/api/v1/capacity/virtualization")).EnumerateArray().Single(h => h.GetProperty("id").GetGuid() == id);
        Assert.True(capacity.GetProperty("allocatedVcpu").GetInt64() > 0);
        Assert.Equal(HttpStatusCode.NoContent, await admin.StatusAsync(HttpMethod.Delete, $"/api/v1/hypervisors/{id}"));
        Assert.False(await server.DbAsync(db => db.LatestMetrics.AnyAsync(l => l.DeviceId == device && l.Metric == M.VmUp)));
    }
}
