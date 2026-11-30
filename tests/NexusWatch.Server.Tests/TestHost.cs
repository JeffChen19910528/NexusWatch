using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NexusWatch.Contracts;
using NexusWatch.Server.Data;
using NexusWatch.Server.Services;
using Testcontainers.PostgreSql;

namespace NexusWatch.Server.Tests;

/// <summary>Real time plus an adjustable offset, so offline and cooldown behaviour can be tested without waiting.</summary>
public sealed class TestClock : TimeProvider
{
    public TimeSpan Offset;
    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Offset;
}

/// <summary>A minimal SMTP server that records messages.</summary>
public sealed class FakeSmtpServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    public ConcurrentQueue<string> Messages { get; } = new();
    public int Port { get; }

    public FakeSmtpServer()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptAsync();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true) _ = HandleAsync(await _listener.AcceptTcpClientAsync());
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using var _ = client;
        using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
        await using var writer = new StreamWriter(client.GetStream(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 fake ESMTP");
        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.StartsWith("DATA", StringComparison.OrdinalIgnoreCase))
            {
                await writer.WriteLineAsync("354 go ahead");
                var body = new StringBuilder();
                while (await reader.ReadLineAsync() is { } data && data != ".") body.AppendLine(data);
                Messages.Enqueue(body.ToString());
                await writer.WriteLineAsync("250 queued");
            }
            else if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
            {
                await writer.WriteLineAsync("221 bye");
                return;
            }
            else await writer.WriteLineAsync("250 ok");
        }
    }

    public void Dispose() => _listener.Stop();
}

public sealed class ServerFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "admin@test.local";
    public const string Password = "Test-Passw0rd-123";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly string _keys = Directory.CreateTempSubdirectory("nexuswatch-keys-").FullName;
    public TestClock Clock { get; } = new();
    public FakeSmtpServer Smtp { get; } = new();
    public string ConnectionString => _postgres.GetConnectionString();

    public async Task InitializeAsync() => await _postgres.StartAsync();

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        Smtp.Dispose();
        Directory.Delete(_keys, true);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:Database"] = ConnectionString,
            ["Workers:Enabled"] = "false",
            ["Bootstrap:AdminEmail"] = AdminEmail,
            ["Bootstrap:AdminPassword"] = Password,
            ["DataProtection:KeyDirectory"] = _keys,
            ["RateLimits:LoginPerMinute"] = "1000",
            ["RateLimits:RegisterPerMinute"] = "1000",
            ["RateLimits:AgentPerMinute"] = "10000",
            ["RateLimits:PerIpPerMinute"] = "100000",
            ["Smtp:Host"] = "127.0.0.1",
            ["Smtp:Port"] = Smtp.Port.ToString(),
            ["Smtp:Security"] = "None",
            ["Serilog:MinimumLevel:Default"] = "Warning",
        };
        foreach (var (key, value) in settings) builder.UseSetting(key, value);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    public async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    public Task InScopeAsync(Func<IServiceProvider, Task> action) => InScopeAsync(async s => { await action(s); return true; });

    public Task<T> DbAsync<T>(Func<NexusDbContext, Task<T>> query) => InScopeAsync(s => query(s.GetRequiredService<NexusDbContext>()));

    public Task EvaluateAsync() => InScopeAsync(async s =>
    {
        await s.GetRequiredService<DeviceStatusService>().RefreshAsync(default);
        await s.GetRequiredService<AlertEngine>().EvaluateAsync(default);
    });

    public Api Anonymous()
    {
        var cookies = new CookieContainer();
        return new Api(CreateDefaultClient(new CookieContainerHandler(cookies)), cookies);
    }

    public async Task<Api> SignInAsync(string email = AdminEmail, string password = Password)
    {
        var api = Anonymous();
        var response = await api.SendAsync(HttpMethod.Post, "/api/v1/auth/login", new { email, password });
        response.EnsureSuccessStatusCode();
        return api;
    }

    public async Task<TestAgent> EnrollAsync(string hostname, string platform = "linux")
    {
        var admin = await SignInAsync();
        var token = (await admin.PostAsync("/api/v1/agents/enrollment-tokens", new { description = hostname, validHours = 1 }))
            .GetProperty("token").GetString()!;
        var http = CreateClient();
        var response = await http.PostAsJsonAsync("/api/v1/agents/register",
            new RegisterRequest(token, hostname, platform, "1.0.0", "test os", ["10.0.0.9"]), Api.Json);
        response.EnsureSuccessStatusCode();
        var identity = (await response.Content.ReadFromJsonAsync<RegisterResponse>(Api.Json))!;
        var agent = new TestAgent(http, identity, Clock);
        agent.UseSecret(identity.Secret);
        return agent;
    }
}

/// <summary>A browser-like client: keeps cookies and sends the CSRF token on state-changing calls.</summary>
public sealed class Api(HttpClient http, CookieContainer cookies)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    public HttpClient Http => http;
    public CookieContainer Cookies => cookies;

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null, bool csrf = true)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        if (csrf && method != HttpMethod.Get)
        {
            var token = (await http.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf")).GetProperty("token").GetString()!;
            request.Headers.Add("X-CSRF-TOKEN", token);
        }
        return await http.SendAsync(request);
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    public async Task<JsonElement> GetAsync(string url) => await ReadAsync(await SendAsync(HttpMethod.Get, url));
    public async Task<JsonElement> PostAsync(string url, object? body = null) => await ReadAsync(await SendAsync(HttpMethod.Post, url, body));
    public async Task<JsonElement> PutAsync(string url, object body) => await ReadAsync(await SendAsync(HttpMethod.Put, url, body));
    public async Task<HttpStatusCode> StatusAsync(HttpMethod method, string url, object? body = null) => (await SendAsync(method, url, body)).StatusCode;

    public async Task<Guid> CreateDeviceAsync(string name, string? environment = null) =>
        (await PostAsync("/api/v1/devices", new { name, type = "Server", environment, enabled = true })).GetProperty("id").GetGuid();
}

public sealed class TestAgent(HttpClient http, RegisterResponse identity, TestClock clock)
{
    public Guid AgentId => identity.AgentId;
    public Guid DeviceId => identity.DeviceId;
    public string Secret { get; private set; } = identity.Secret;
    public HttpClient Http => http;

    public void UseSecret(string secret)
    {
        Secret = secret;
        http.DefaultRequestHeaders.Authorization = new(AgentAuth.Scheme, $"{identity.AgentId}.{secret}");
    }

    public Task<HttpResponseMessage> HeartbeatRawAsync(params CollectorStatusDto[] collectors) => http.PostAsJsonAsync("/api/v1/agents/heartbeat",
        new HeartbeatRequest("1.0.0", clock.GetUtcNow(), 0, 0, clock.GetUtcNow(), [.. collectors], []), Api.Json);

    public async Task<HeartbeatResponse> HeartbeatAsync(params CollectorStatusDto[] collectors)
    {
        var response = await HeartbeatRawAsync(collectors);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<HeartbeatResponse>(Api.Json))!;
    }

    public async Task<MetricBatchResponse> SendAsync(params MetricSampleDto[] samples) => await SendBatchAsync(new MetricBatchRequest([.. samples]));

    public async Task<MetricBatchResponse> SendBatchAsync(MetricBatchRequest batch)
    {
        var response = await http.PostAsJsonAsync("/api/v1/agents/metrics", batch, Api.Json);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<MetricBatchResponse>(Api.Json))!;
    }

    public MetricSampleDto Sample(string metric, double value, int secondsAgo = 0, params (string, string)[] dimensions) =>
        MetricSampleDto.Of(metric, value, clock.GetUtcNow().AddSeconds(-secondsAgo), dimensions);
}

[CollectionDefinition("server")]
public sealed class ServerCollection : ICollectionFixture<ServerFixture>;
