using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Contracts;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Tests;

[Collection("server")]
public class AuthenticationTests(ServerFixture server)
{
    [Theory]
    [InlineData("/api/v1/devices")]
    [InlineData("/api/v1/overview")]
    [InlineData("/api/v1/alerts")]
    [InlineData("/api/v1/agents")]
    [InlineData("/api/v1/audit-logs")]
    [InlineData("/api/v1/users")]
    [InlineData("/api/v1/metrics/latest?deviceId=00000000-0000-0000-0000-000000000000")]
    public async Task Anonymous_requests_are_rejected_with_401(string url) =>
        Assert.Equal(HttpStatusCode.Unauthorized, await server.Anonymous().StatusAsync(HttpMethod.Get, url));

    [Fact]
    public async Task The_signed_in_administrator_has_every_permission()
    {
        var admin = await server.SignInAsync();
        var me = await admin.GetAsync("/api/v1/auth/me");
        Assert.Equal(Perm.Descriptions.Count, me.GetProperty("permissions").GetArrayLength());
    }

    [Fact]
    public async Task A_wrong_password_fails_and_repeated_failures_lock_the_account()
    {
        var admin = await server.SignInAsync();
        var email = $"lock-{Guid.NewGuid():N}@test.local";
        await admin.PostAsync("/api/v1/users", new { email, role = "Viewer", password = ServerFixture.Password });
        var attacker = server.Anonymous();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, await attacker.StatusAsync(HttpMethod.Post, "/api/v1/auth/login", new { email, password = "wrong-password" }));
        Assert.Equal(HttpStatusCode.Unauthorized, await attacker.StatusAsync(HttpMethod.Post, "/api/v1/auth/login", new { email, password = ServerFixture.Password }));
        var log = await admin.GetAsync($"/api/v1/audit-logs?actor={email}&success=false");
        Assert.True(log.GetProperty("total").GetInt32() >= 5);
    }

    [Fact]
    public async Task Passwords_are_hashed_and_weak_ones_are_refused()
    {
        var admin = await server.SignInAsync();
        Assert.Equal(HttpStatusCode.BadRequest, await admin.StatusAsync(HttpMethod.Post, "/api/v1/users", new { email = "weak@test.local", role = "Viewer", password = "short" }));
        var hash = await server.DbAsync(db => db.Users.Where(u => u.Email == ServerFixture.AdminEmail).Select(u => u.PasswordHash).FirstAsync());
        Assert.DoesNotContain(ServerFixture.Password, hash);
    }

    [Fact]
    public async Task State_changing_requests_without_a_csrf_token_are_rejected()
    {
        var admin = await server.SignInAsync();
        var response = await admin.SendAsync(HttpMethod.Post, "/api/v1/devices", new { name = "csrf", type = "Server" }, csrf: false);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("CSRF", await response.Content.ReadAsStringAsync());
        Assert.False(await server.DbAsync(db => db.Devices.AnyAsync(d => d.Name == "csrf")));
    }

    private async Task<Api> UserAsync(Api admin, string role)
    {
        var email = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}@test.local";
        await admin.PostAsync("/api/v1/users", new { email, role, password = ServerFixture.Password });
        return await server.SignInAsync(email);
    }

    [Fact]
    public async Task Viewers_can_read_but_not_change_anything()
    {
        var admin = await server.SignInAsync();
        var device = await admin.CreateDeviceAsync("rbac-viewer");
        var viewer = await UserAsync(admin, "Viewer");

        await viewer.GetAsync("/api/v1/devices");
        foreach (var (method, url, body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Post, "/api/v1/devices", new { name = "x", type = "Server" }),
            (HttpMethod.Delete, $"/api/v1/devices/{device}", null),
            (HttpMethod.Post, "/api/v1/agents/enrollment-tokens", new { description = "x", validHours = 1 }),
            (HttpMethod.Post, $"/api/v1/alerts/{Guid.NewGuid()}/acknowledge", new { }),
            (HttpMethod.Post, "/api/v1/network/probes", new { deviceId = device, name = "x", type = "Tcp", target = "localhost", port = 1, intervalSeconds = 60, timeoutMs = 500 }),
            (HttpMethod.Put, "/api/v1/settings", new { rawRetentionDays = 3 }),
            (HttpMethod.Get, "/api/v1/audit-logs", null),
            (HttpMethod.Get, "/api/v1/users", null),
            (HttpMethod.Get, "/api/v1/notification-channels", null),
        })
            Assert.Equal(HttpStatusCode.Forbidden, await viewer.StatusAsync(method, url, body));
    }

    [Fact]
    public async Task Operators_manage_devices_and_alerts_but_not_security_settings()
    {
        var admin = await server.SignInAsync();
        var op = await UserAsync(admin, "Operator");
        var device = await op.CreateDeviceAsync("rbac-operator");
        Assert.Equal(HttpStatusCode.NotFound, await op.StatusAsync(HttpMethod.Post, $"/api/v1/alerts/{Guid.NewGuid()}/resolve"));
        Assert.Equal(HttpStatusCode.Forbidden, await op.StatusAsync(HttpMethod.Delete, $"/api/v1/devices/{device}"));
        Assert.Equal(HttpStatusCode.Forbidden, await op.StatusAsync(HttpMethod.Get, "/api/v1/users"));
        Assert.Equal(HttpStatusCode.Forbidden, await op.StatusAsync(HttpMethod.Post, "/api/v1/agents/enrollment-tokens", new { description = "x", validHours = 1 }));
    }

    [Fact]
    public async Task The_last_administrator_cannot_be_demoted()
    {
        var admin = await server.SignInAsync();
        var users = await admin.GetAsync("/api/v1/users");
        var me = users.EnumerateArray().Single(u => u.GetProperty("email").GetString() == ServerFixture.AdminEmail);
        Assert.Equal(HttpStatusCode.Conflict, await admin.StatusAsync(HttpMethod.Put, $"/api/v1/users/{me.GetProperty("id").GetString()}", new { role = "Viewer", disabled = false }));
    }

    [Fact]
    public async Task Disabling_a_user_ends_their_existing_session_within_the_revalidation_interval()
    {
        var admin = await server.SignInAsync();
        var email = $"disable-{Guid.NewGuid():N}@test.local";
        var id = (await admin.PostAsync("/api/v1/users", new { email, role = "Viewer", password = ServerFixture.Password })).GetProperty("id").GetString();
        var user = await server.SignInAsync(email);
        await user.GetAsync("/api/v1/devices");
        await admin.PutAsync($"/api/v1/users/{id}", new { role = "Viewer", disabled = true });
        var before = server.Clock.Offset;
        try
        {
            server.Clock.Offset += TimeSpan.FromMinutes(2);
            Assert.Equal(HttpStatusCode.Unauthorized, await user.StatusAsync(HttpMethod.Get, "/api/v1/devices"));
        }
        finally { server.Clock.Offset = before; }
    }

    [Fact]
    public async Task Device_changes_are_audited()
    {
        var admin = await server.SignInAsync();
        var id = await admin.CreateDeviceAsync("audited-device");
        await admin.PutAsync($"/api/v1/devices/{id}", new { name = "audited-device-2", type = "Server", enabled = true });
        await admin.StatusAsync(HttpMethod.Delete, $"/api/v1/devices/{id}");
        var actions = await server.DbAsync(db => db.AuditLogs.Where(a => a.TargetId == id.ToString()).Select(a => a.Action + "|" + a.Actor).ToListAsync());
        Assert.Equal(["device.create|" + ServerFixture.AdminEmail, "device.delete|" + ServerFixture.AdminEmail, "device.update|" + ServerFixture.AdminEmail], actions.Order());
    }

    [Fact]
    public async Task Stored_credentials_are_encrypted_and_never_returned()
    {
        var admin = await server.SignInAsync();
        var device = await admin.CreateDeviceAsync("secret-holder");
        const string auth = "SnmpAuthSecret-9911";
        const string privacy = "SnmpPrivSecret-9922";
        await admin.PutAsync($"/api/v1/network/devices/{device}/snmp", new
        {
            address = "192.0.2.10", port = 161, version = "v3", allowLegacyV2c = false, username = "monitor", authProtocol = "SHA256",
            authPassword = auth, privacyProtocol = "AES", privacyPassword = privacy, intervalSeconds = 60, timeoutMs = 1000, retries = 0, enabled = false,
        });
        await admin.PostAsync("/api/v1/hypervisors", new { deviceId = device, name = "vc", endpoint = "https://vc.invalid", username = "ro", password = "VcSecret-7731", intervalSeconds = 60, enabled = false });
        await admin.PostAsync("/api/v1/notification-channels", new { name = "hook", type = "Webhook", enabled = false, target = "https://hooks.invalid/x", secret = "HookSecret-5512", minimumSeverity = "Warning", sendRecovery = true, maxPerHour = 5 });

        foreach (var url in new[] { "/api/v1/network/devices", "/api/v1/hypervisors", "/api/v1/notification-channels", "/api/v1/audit-logs?pageSize=200" })
        {
            var body = (await admin.GetAsync(url)).GetRawText();
            foreach (var secret in new[] { auth, privacy, "VcSecret-7731", "HookSecret-5512" }) Assert.DoesNotContain(secret, body);
        }
        var stored = await server.DbAsync(db => db.NetworkDevices.Where(n => n.DeviceId == device).Select(n => n.ProtectedAuthPassword).FirstAsync());
        Assert.NotNull(stored);
        Assert.DoesNotContain(auth, stored);
    }

    [Fact]
    public async Task A_stored_password_is_not_reused_for_a_different_endpoint()
    {
        var admin = await server.SignInAsync();
        var device = await admin.CreateDeviceAsync("vc-move");
        var body = new { deviceId = device, name = "vc-move", endpoint = "https://one.invalid", username = "ro", password = (string?)"pw-123456", intervalSeconds = 60, enabled = false };
        var id = (await admin.PostAsync("/api/v1/hypervisors", body)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, await admin.StatusAsync(HttpMethod.Put, $"/api/v1/hypervisors/{id}",
            body with { endpoint = "https://attacker.invalid", password = null }));
    }

    [Theory]
    [InlineData("Tcp", "10.0.0.0/24", 80)]
    [InlineData("Icmp", "10.0.0.1-254", null)]
    [InlineData("Tcp", "a.example,b.example", 80)]
    [InlineData("Tcp", "host.example", null)]
    [InlineData("Http", "file:///etc/passwd", null)]
    [InlineData("Http", "http://user:pass@host.example/", null)]
    public async Task Probe_targets_must_be_a_single_explicit_endpoint(string type, string target, int? port)
    {
        var admin = await server.SignInAsync();
        var device = await admin.CreateDeviceAsync($"probe-validation-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.BadRequest, await admin.StatusAsync(HttpMethod.Post, "/api/v1/network/probes",
            new { deviceId = device, name = "bad", type, target, port, intervalSeconds = 60, timeoutMs = 500, retries = 0, enabled = true }));
    }

    [Fact]
    public async Task Search_input_is_treated_as_data_not_sql_or_a_pattern()
    {
        var admin = await server.SignInAsync();
        await admin.CreateDeviceAsync("searchable-100%-device");
        var injected = await admin.GetAsync("/api/v1/devices?search=" + Uri.EscapeDataString("'; DROP TABLE \"MonitoredDevices\"; --"));
        Assert.Equal(0, injected.GetProperty("total").GetInt32());
        var percent = await admin.GetAsync("/api/v1/devices?search=" + Uri.EscapeDataString("100%-"));
        Assert.Equal(1, percent.GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("login failed password=Hunter2! for bob", "Hunter2!")]
    [InlineData("connect with token: abc.def-123", "abc.def-123")]
    [InlineData("GET https://svc:p4ss@host/path", "p4ss")]
    [InlineData("Authorization Bearer-abcdef", "Bearer-abcdef")]
    public void Free_text_from_agents_is_redacted(string input, string secret) => Assert.DoesNotContain(secret, Redactor.Redact(input));

    [Fact]
    public async Task Security_headers_are_present()
    {
        var response = await server.Anonymous().Http.GetAsync("/api/v1/devices");
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("default-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}

[Collection("server")]
public class AgentAuthenticationTests(ServerFixture server)
{
    private async Task<(Api Admin, string Token)> TokenAsync(int hours = 1)
    {
        var admin = await server.SignInAsync();
        var token = (await admin.PostAsync("/api/v1/agents/enrollment-tokens", new { description = "t", validHours = hours })).GetProperty("token").GetString()!;
        return (admin, token);
    }

    private Task<HttpResponseMessage> RegisterAsync(string token) => server.CreateClient().PostAsJsonAsync("/api/v1/agents/register",
        new RegisterRequest(token, "host-a", "windows", "1.0.0", "os", []), Api.Json);

    [Fact]
    public async Task Registration_requires_a_valid_unused_unexpired_token()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await RegisterAsync("not-a-token")).StatusCode);
        var (_, token) = await TokenAsync();
        Assert.Equal(HttpStatusCode.OK, (await RegisterAsync(token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RegisterAsync(token)).StatusCode);

        var (_, expiring) = await TokenAsync();
        server.Clock.Offset += TimeSpan.FromMinutes(61);
        try { Assert.Equal(HttpStatusCode.Unauthorized, (await RegisterAsync(expiring)).StatusCode); }
        finally { server.Clock.Offset -= TimeSpan.FromMinutes(61); }
    }

    [Fact]
    public async Task A_token_can_be_used_only_once_even_concurrently()
    {
        var (_, token) = await TokenAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => RegisterAsync(token)));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
    }

    [Fact]
    public async Task Only_hashes_of_agent_secrets_are_stored()
    {
        var agent = await server.EnrollAsync("hash-check");
        var hashes = await server.DbAsync(db => db.AgentCredentials.Where(c => c.AgentId == agent.AgentId).Select(c => c.SecretHash).ToListAsync());
        Assert.DoesNotContain(agent.Secret, hashes);
        Assert.Equal(Secrets.Hash(agent.Secret), Assert.Single(hashes));
    }

    [Fact]
    public async Task Agent_credentials_do_not_grant_user_access_and_users_cannot_impersonate_agents()
    {
        var agent = await server.EnrollAsync("scope-check");
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.Http.GetAsync("/api/v1/devices")).StatusCode);
        var admin = await server.SignInAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, await admin.StatusAsync(HttpMethod.Post, "/api/v1/agents/metrics", new MetricBatchRequest([])));
    }

    [Fact]
    public async Task A_wrong_secret_is_rejected()
    {
        var agent = await server.EnrollAsync("wrong-secret");
        agent.UseSecret("guess");
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.HeartbeatRawAsync()).StatusCode);
    }

    [Fact]
    public async Task Revocation_takes_effect_immediately()
    {
        var agent = await server.EnrollAsync("revoked");
        await agent.HeartbeatAsync();
        var admin = await server.SignInAsync();
        await admin.PostAsync($"/api/v1/agents/{agent.AgentId}/revoke");
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.HeartbeatRawAsync()).StatusCode);
    }

    [Fact]
    public async Task Rotation_keeps_the_old_secret_until_the_new_one_is_proven()
    {
        var agent = await server.EnrollAsync("rotating");
        var admin = await server.SignInAsync();
        await admin.PostAsync($"/api/v1/agents/{agent.AgentId}/rotate");
        Assert.True((await agent.HeartbeatAsync()).RotateCredential);

        var old = agent.Secret;
        var lost = (await (await agent.Http.PostAsync("/api/v1/agents/credentials/rotate", null)).Content.ReadFromJsonAsync<RotateCredentialResponse>())!.Secret;
        // The response may never arrive: the old secret must still work, and a second attempt supersedes the first.
        await agent.HeartbeatAsync();
        var fresh = (await (await agent.Http.PostAsync("/api/v1/agents/credentials/rotate", null)).Content.ReadFromJsonAsync<RotateCredentialResponse>())!.Secret;
        agent.UseSecret(lost);
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.HeartbeatRawAsync()).StatusCode);

        agent.UseSecret(fresh);
        Assert.False((await agent.HeartbeatAsync()).RotateCredential);
        agent.UseSecret(old);
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.HeartbeatRawAsync()).StatusCode);
    }
}
