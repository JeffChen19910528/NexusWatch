using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Monitoring;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Tests;

/// <summary>Defects found by penetration testing. Each test fails on the code that had the defect.</summary>
[Collection("server")]
public class SecurityRegressionTests(ServerFixture server)
{
    [Fact]
    public async Task Agents_behind_one_address_have_separate_rate_budgets()
    {
        var first = await server.EnrollAsync($"nat-a-{Guid.NewGuid():N}");
        var second = await server.EnrollAsync($"nat-b-{Guid.NewGuid():N}");
        await using var limited = server.WithWebHostBuilder(b => b.UseSetting("RateLimits:AgentPerMinute", "2"));

        async Task<HttpStatusCode> BeatAsync(TestAgent agent)
        {
            var client = limited.CreateClient();
            client.DefaultRequestHeaders.Authorization = agent.Http.DefaultRequestHeaders.Authorization;
            var heartbeat = new HeartbeatRequest("1.0.0", server.Clock.GetUtcNow(), 0, 0, null, [], []);
            return (await client.PostAsJsonAsync("/api/v1/agents/heartbeat", heartbeat, Api.Json)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await BeatAsync(first));
        Assert.Equal(HttpStatusCode.OK, await BeatAsync(first));
        Assert.Equal(HttpStatusCode.TooManyRequests, await BeatAsync(first));
        Assert.Equal(HttpStatusCode.OK, await BeatAsync(second));
    }

    [Fact]
    public async Task An_agent_header_does_not_switch_off_csrf_protection_for_user_endpoints()
    {
        var admin = await server.SignInAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/groups")
        {
            Content = JsonContent.Create(new { name = $"csrf-{Guid.NewGuid():N}" }),
        };
        request.Headers.TryAddWithoutValidation("Authorization", "NexusAgent anything");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.Http.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task An_agent_cannot_create_series_without_bound()
    {
        var agent = await server.EnrollAsync($"series-{Guid.NewGuid():N}");
        await using var limited = server.WithWebHostBuilder(b => b.UseSetting("Agents:MaxSeriesPerAgent", "3"));
        var client = limited.CreateClient();
        client.DefaultRequestHeaders.Authorization = agent.Http.DefaultRequestHeaders.Authorization;
        async Task<MetricBatchResponse> SendAsync(params MetricSampleDto[] samples)
        {
            var response = await client.PostAsJsonAsync("/api/v1/agents/metrics", new MetricBatchRequest([.. samples]), Api.Json);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<MetricBatchResponse>(Api.Json))!;
        }
        MetricSampleDto Disk(string name, int secondsAgo = 0) => agent.Sample(M.DiskUsage, 1, secondsAgo, ("disk", name));
        Task<int> SeriesAsync() => server.DbAsync(db => db.LatestMetrics.CountAsync(l => l.DeviceId == agent.DeviceId && l.Metric != M.DeviceUp));

        // A series cannot be started with old data, which would let it age out and free its place at once.
        Assert.Equal(1, (await SendAsync(Disk("old", secondsAgo: 2 * 86400))).Rejected);

        // Concurrent batches share the same free places.
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => SendAsync(Disk($"a{i}"), Disk($"b{i}"))));
        Assert.Equal(3, results.Sum(r => r.Accepted));
        Assert.Equal(13, results.Sum(r => r.Rejected));
        Assert.Equal(3, await SeriesAsync());

        // Known series keep working when the limit is reached; refused ones leave nothing behind.
        var known = await server.DbAsync(db => db.LatestMetrics.Where(l => l.DeviceId == agent.DeviceId && l.Metric == M.DiskUsage)
            .Select(l => l.DimensionKey).FirstAsync());
        var custom = $"custom.s{Guid.NewGuid():N}";
        var reply = await SendAsync(Disk(DimensionKey.Parse(known)["disk"], secondsAgo: 1),
            new MetricSampleDto(custom, 1, "count", server.Clock.GetUtcNow(), null));
        Assert.Equal((1, 1), (reply.Accepted, reply.Rejected));
        Assert.Contains("limit of 3", Assert.Single(reply.RejectionReasons));
        Assert.False(await server.DbAsync(db => db.MetricDefinitions.AnyAsync(d => d.Name == custom)));
    }

    [Fact]
    public async Task A_refused_user_update_changes_nothing()
    {
        var admin = await server.SignInAsync();
        var email = $"atomic-{Guid.NewGuid():N}@test.local";
        var id = (await admin.PostAsync("/api/v1/users", new { email, role = "Viewer", password = ServerFixture.Password }))
            .GetProperty("id").GetString();

        Assert.Equal(HttpStatusCode.BadRequest, await admin.StatusAsync(HttpMethod.Put, $"/api/v1/users/{id}",
            new { role = "Operator", disabled = true, newPassword = "short" }));

        var me = await (await server.SignInAsync(email)).GetAsync("/api/v1/auth/me");
        Assert.Equal("Viewer", me.GetProperty("roles")[0].GetString());
    }

    [Theory]
    [InlineData("""{"samples":[null]}""")]
    [InlineData("""{"samples":[],"inventory":{"collectedAt":"{now}","services":[null],"events":[null],"networkInterfaces":[null,{"name":"e"}]}}""")]
    [InlineData("""{"samples":[],"inventory":{"collectedAt":"{now}","iis":{"installed":true},"system":{}}}""")]
    [InlineData("""{"samples":[{"metric":"custom.thing","value":1,"unit":"\u0000","timestamp":"{now}"}]}""")]
    [InlineData("""{"samples":[],"inventory":{"collectedAt":"{now}","events":[{"sourceKey":"k\u0000","message":"m\u0000","timestamp":"{now}"}]}}""")]
    public async Task Malformed_agent_batches_are_handled_without_a_server_error(string body)
    {
        var agent = await server.EnrollAsync($"malformed-{Guid.NewGuid():N}");
        var json = body.Replace("{now}", server.Clock.GetUtcNow().ToString("O"));
        var response = await agent.Http.PostAsync("/api/v1/agents/metrics", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Nul_characters_and_impossible_dates_are_not_server_errors()
    {
        var admin = await server.SignInAsync();
        Assert.Equal(HttpStatusCode.BadRequest, await admin.StatusAsync(HttpMethod.Get, "/api/v1/devices?search=%00"));
        Assert.Equal(HttpStatusCode.BadRequest, await admin.StatusAsync(HttpMethod.Get, "/api/v1/iis/statistics?to=0001-01-01T00:00:00Z"));
        Assert.Equal(HttpStatusCode.Created, await admin.StatusAsync(HttpMethod.Post, "/api/v1/groups", new { name = $"nul\0{Guid.NewGuid():N}" }));
        var agent = await server.EnrollAsync($"beat-{Guid.NewGuid():N}");
        var beat = await agent.Http.PostAsync("/api/v1/agents/heartbeat", new StringContent(
            """{"agentVersion":"1\u0000","sentAt":"2026-01-01T00:00:00Z","collectors":[null],"ipAddresses":[null]}""",
            Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, beat.StatusCode);
    }

    [Theory]
    [InlineData("http://evil.example", HttpStatusCode.Forbidden)]
    [InlineData("http://localhost", HttpStatusCode.OK)]
    public async Task The_realtime_hub_accepts_only_its_own_origin(string origin, HttpStatusCode expected)
    {
        var admin = await server.SignInAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/hubs/monitoring/negotiate?negotiateVersion=1");
        request.Headers.Add("Origin", origin);
        Assert.Equal(expected, (await admin.Http.SendAsync(request)).StatusCode);
    }

    [Theory]
    [InlineData(ProbeKind.Icmp, "169.254.169.254")]
    [InlineData(ProbeKind.Tcp, "fd00:ec2::254")]
    public async Task Cloud_metadata_addresses_are_never_probed(ProbeKind kind, string target)
    {
        var result = await new ProbeRunner().RunAsync(new ProbeSpec(kind, target, 80, null, 500, 0), default);
        Assert.False(result.Up);
        Assert.Contains("disallowed", result.Message);
    }
}

/// <summary>The set-based rewrites must behave like the row-by-row code they replaced.</summary>
[Collection("server")]
public class SetBasedStorageTests(ServerFixture server)
{
    [Fact]
    public async Task A_service_list_replaces_the_previous_one_but_remembers_watched_services()
    {
        var admin = await server.SignInAsync();
        var agent = await server.EnrollAsync($"svc-{Guid.NewGuid():N}");
        Task SendAsync(params ServiceDto[] services) => agent.SendBatchAsync(
            new MetricBatchRequest([], new InventoryDto { CollectedAt = server.Clock.GetUtcNow(), Services = [.. services] }));

        await SendAsync(new ServiceDto("postgresql", "db", ServiceState.Running, "Auto", null),
            new ServiceDto("watched", "w", ServiceState.Running, "Auto", null),
            new ServiceDto("temporary", "t", ServiceState.Running, "Auto", null));
        await admin.PutAsyncNoContent("/api/v1/services/watch", new { deviceId = agent.DeviceId, name = "watched", watched = true });
        server.Clock.Offset += TimeSpan.FromSeconds(1);
        await SendAsync(new ServiceDto("postgresql", "db", ServiceState.Stopped, "Auto", null));

        var rows = await server.DbAsync(db => db.MonitoredServices.AsNoTracking()
            .Where(s => s.DeviceId == agent.DeviceId).ToDictionaryAsync(s => s.Name));
        Assert.Equal(["postgresql", "watched"], rows.Keys.Order());
        Assert.Equal(ServiceState.Stopped, rows["postgresql"].State);
        Assert.NotNull(rows["postgresql"].LastRunningAt);
        Assert.True(rows["postgresql"].IsDatabaseCandidate);
        Assert.False(rows["watched"].IsDatabaseCandidate);
        Assert.Equal(ServiceState.Other, rows["watched"].State);
        Assert.True(rows["watched"].IsWatched);
    }

    [Fact]
    public async Task The_disk_forecast_computed_by_the_database_matches_the_one_computed_in_memory()
    {
        var admin = await server.SignInAsync();
        var device = await admin.CreateDeviceAsync($"forecast-{Guid.NewGuid():N}");
        const string disk = "disk=C:";
        var now = server.Clock.GetUtcNow();
        var hour = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero);
        var history = Enumerable.Range(1, 400)
            .Select(i => new Observation(hour.AddHours(-i), 500 - i * 0.5 + i % 7)).ToList();
        await server.DbAsync(async db =>
        {
            db.MetricRollups.AddRange(history.Select(o => new MetricRollup
            {
                ResolutionSeconds = 3600, DeviceId = device, Metric = M.DiskUsed, DimensionKey = disk,
                BucketStart = o.Timestamp, Min = o.Value, Max = o.Value, Sum = o.Value, Count = 1,
            }));
            db.LatestMetrics.Add(new LatestMetric { DeviceId = device, Metric = M.DiskUsed, DimensionKey = disk, Timestamp = now, Value = 500 });
            db.LatestMetrics.Add(new LatestMetric { DeviceId = device, Metric = M.DiskTotal, DimensionKey = disk, Timestamp = now, Value = 1000 });
            return await db.SaveChangesAsync();
        });

        var actual = (await admin.GetAsync($"/api/v1/capacity/disks?deviceId={device}"))[0].GetProperty("forecast");
        var expected = CapacityPlanner.Forecast(history.OrderBy(o => o.Timestamp).ToList(), 1000);
        Assert.Equal(expected.PointCount, actual.GetProperty("pointCount").GetInt32());
        Assert.Equal(expected.Confidence.ToString(), actual.GetProperty("confidence").GetString());
        Assert.Equal(expected.GrowthPerDay!.Value, actual.GetProperty("growthPerDay").GetDouble(), 6);
        Assert.Equal(expected.RSquared!.Value, actual.GetProperty("rSquared").GetDouble(), 6);
        Assert.Equal(expected.DaysUntilExhaustion!.Value, actual.GetProperty("daysUntilExhaustion").GetDouble(), 4);
    }
}

file static class ApiExtensions
{
    public static async Task PutAsyncNoContent(this Api api, string url, object body) =>
        Assert.Equal(HttpStatusCode.NoContent, await api.StatusAsync(HttpMethod.Put, url, body));
}
