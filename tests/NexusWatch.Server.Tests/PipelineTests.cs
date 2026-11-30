using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NexusWatch.Agent.Core;
using NexusWatch.Contracts;
using NexusWatch.Core;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Tests;

[Collection("server")]
public class IngestionTests(ServerFixture server)
{
    [Fact]
    public async Task Replayed_batches_are_not_stored_twice()
    {
        var agent = await server.EnrollAsync("dedup");
        MetricSampleDto[] batch = [agent.Sample(M.CpuUsage, 10, 20), agent.Sample(M.CpuUsage, 20, 10), agent.Sample(M.DiskUsage, 50, 10, ("disk", "/"))];
        Assert.Equal((3, 0), ((await agent.SendAsync(batch)) is var first ? first.Accepted : 0, first.Duplicates));
        var again = await agent.SendAsync(batch);
        Assert.Equal((0, 3), (again.Accepted, again.Duplicates));
        Assert.Equal(3, await server.DbAsync(db => db.MetricSamples.CountAsync(s => s.DeviceId == agent.DeviceId)));
    }

    [Fact]
    public async Task Latest_value_is_not_overwritten_by_older_replayed_data()
    {
        var agent = await server.EnrollAsync("latest");
        await agent.SendAsync(agent.Sample(M.CpuUsage, 70));
        await agent.SendAsync(agent.Sample(M.CpuUsage, 5, 600));
        var latest = await server.DbAsync(db => db.LatestMetrics.SingleAsync(l => l.DeviceId == agent.DeviceId && l.Metric == M.CpuUsage));
        Assert.Equal(70, latest.Value);
    }

    [Fact]
    public async Task Invalid_samples_are_rejected_with_reasons_and_valid_ones_kept()
    {
        var agent = await server.EnrollAsync("validation");
        var now = server.Clock.GetUtcNow();
        var response = await agent.SendAsync(
            agent.Sample(M.CpuUsage, 33),
            agent.Sample(M.CpuUsage, 140, 1),
            agent.Sample(M.MemUsed, -1),
            new MetricSampleDto(M.MemTotal, 1, MetricUnits.Percent, now),
            new MetricSampleDto("Bad Name!", 1, "count", now),
            new MetricSampleDto(M.CpuUsage, 1, MetricUnits.Percent, now.AddHours(1)),
            new MetricSampleDto(M.CpuUsage, 1, MetricUnits.Percent, now.AddDays(-30)),
            agent.Sample(M.DeviceUp, 1),
            agent.Sample(M.ProbeUp, 1));
        Assert.Equal((1, 8), (response.Accepted, response.Rejected));
        Assert.Contains(response.RejectionReasons, r => r.Contains("reserved"));
        Assert.Contains(response.RejectionReasons, r => r.Contains("unit"));
    }

    [Fact]
    public async Task An_oversized_batch_is_refused()
    {
        var agent = await server.EnrollAsync("oversized");
        var samples = Enumerable.Range(0, ProtocolLimits.MaxSamplesPerBatch + 1).Select(i => agent.Sample(M.CpuUsage, 1, i)).ToList();
        var response = await System.Net.Http.Json.HttpClientJsonExtensions.PostAsJsonAsync(agent.Http, "/api/v1/agents/metrics", new MetricBatchRequest(samples));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Inventory_is_applied_and_stale_snapshots_are_ignored()
    {
        var agent = await server.EnrollAsync("inventory", "windows");
        InventoryDto Inventory(int secondsAgo, string poolState) => new()
        {
            CollectedAt = server.Clock.GetUtcNow().AddSeconds(-secondsAgo),
            Services = [new ServiceDto("W3SVC", "Web", ServiceState.Running, "Auto", "Running")],
            Processes = [new ProcessDto(4, "System", 1.5, 100, 200)],
            Iis = new IisInventoryDto(true, "Running", [], [new IisAppPoolDto("DefaultAppPool", poolState, null, null, null, null, [])]),
            Events = [new DeviceEventDto("System:1", "System", "Error", "failed with password=abc123", server.Clock.GetUtcNow())],
        };
        await agent.SendBatchAsync(new([], Inventory(10, "Started")));
        await agent.SendBatchAsync(new([], Inventory(500, "Stopped"))); // replayed old snapshot
        var admin = await server.SignInAsync();
        var pools = await admin.GetAsync($"/api/v1/iis/application-pools?deviceId={agent.DeviceId}");
        Assert.Equal("Started", pools[0].GetProperty("state").GetString());
        Assert.Equal(1, (await admin.GetAsync($"/api/v1/services?deviceId={agent.DeviceId}")).GetProperty("total").GetInt32());
        var events = await admin.GetAsync($"/api/v1/events?deviceId={agent.DeviceId}");
        Assert.Equal(1, events.GetProperty("total").GetInt32());
        Assert.DoesNotContain("abc123", events.GetRawText());
    }

    [Fact]
    public async Task Watched_services_are_sent_to_the_agent_as_policy()
    {
        var agent = await server.EnrollAsync("watching");
        await agent.SendBatchAsync(new([], new InventoryDto
        {
            CollectedAt = server.Clock.GetUtcNow(),
            Services = [new ServiceDto("nginx.service", "nginx", ServiceState.Running, "enabled", "active")],
        }));
        var admin = await server.SignInAsync();
        await admin.PutAsync("/api/v1/services/watch", new { deviceId = agent.DeviceId, name = "nginx.service", watched = true });
        Assert.Equal(["nginx.service"], (await agent.HeartbeatAsync()).Policy.WatchedServices);
    }
}

[Collection("server")]
public class AlertingFlowTests(ServerFixture server)
{
    private async Task<List<JsonElement>> AlertsAsync(Guid device, string query = "")
    {
        var admin = await server.SignInAsync();
        return (await admin.GetAsync($"/api/v1/alerts?deviceId={device}{query}&pageSize=100")).GetProperty("items").EnumerateArray().ToList();
    }

    private static string Text(JsonElement e, string name) => e.GetProperty(name).GetString()!;

    [Fact]
    public async Task A_disk_alert_triggers_escalates_deduplicates_and_recovers()
    {
        var agent = await server.EnrollAsync("alert-disk");
        await agent.HeartbeatAsync();
        await agent.SendAsync(agent.Sample(M.DiskUsage, 85, 20, ("disk", "/data")));
        await server.EvaluateAsync();
        await server.EvaluateAsync();
        var alert = Assert.Single(await AlertsAsync(agent.DeviceId));
        Assert.Equal(("Warning", "Triggered"), (Text(alert, "severity"), Text(alert, "status")));

        await agent.SendAsync(agent.Sample(M.DiskUsage, 96, 10, ("disk", "/data")));
        await server.EvaluateAsync();
        alert = Assert.Single(await AlertsAsync(agent.DeviceId));
        Assert.Equal("Critical", Text(alert, "severity"));
        var health = await server.DbAsync(db => db.Devices.Where(d => d.Id == agent.DeviceId).Select(d => d.Health).FirstAsync());
        Assert.Equal(HealthStatus.Critical, health);

        await agent.SendAsync(agent.Sample(M.DiskUsage, 40, 0, ("disk", "/data")));
        await server.EvaluateAsync();
        alert = Assert.Single(await AlertsAsync(agent.DeviceId));
        Assert.Equal(("Resolved", "system"), (Text(alert, "status"), Text(alert, "resolvedBy")));
    }

    [Fact]
    public async Task A_sustained_rule_waits_for_the_full_window()
    {
        var agent = await server.EnrollAsync("alert-sustain");
        await agent.HeartbeatAsync();
        await agent.SendAsync(agent.Sample(M.CpuUsage, 20, 150), agent.Sample(M.CpuUsage, 99, 30), agent.Sample(M.CpuUsage, 99));
        await server.EvaluateAsync();
        Assert.Empty(await AlertsAsync(agent.DeviceId));

        var other = await server.EnrollAsync("alert-sustained");
        await other.HeartbeatAsync();
        await other.SendAsync(Enumerable.Range(0, 6).Select(i => other.Sample(M.CpuUsage, 99, i * 30)).ToArray());
        await server.EvaluateAsync();
        Assert.Equal("Critical", Text(Assert.Single(await AlertsAsync(other.DeviceId)), "severity"));
    }

    [Fact]
    public async Task Acknowledge_records_owner_and_cooldown_reopens_without_a_new_alert()
    {
        var agent = await server.EnrollAsync("alert-ack");
        await agent.HeartbeatAsync();
        await agent.SendAsync(agent.Sample(M.IisPoolUp, 0, 30, ("apppool", "Api")));
        await server.EvaluateAsync();
        var id = Assert.Single(await AlertsAsync(agent.DeviceId)).GetProperty("id").GetGuid();

        var admin = await server.SignInAsync();
        await admin.PostAsync($"/api/v1/alerts/{id}/acknowledge", new { note = "looking" });
        var detail = await admin.GetAsync($"/api/v1/alerts/{id}");
        Assert.Equal("Acknowledged", Text(detail.GetProperty("alert"), "status"));
        Assert.Equal(ServerFixture.AdminEmail, Text(detail.GetProperty("alert"), "owner"));
        Assert.Equal("looking", Text(detail.GetProperty("acknowledgments")[0], "note"));

        await agent.SendAsync(agent.Sample(M.IisPoolUp, 1, 20, ("apppool", "Api")));
        await server.EvaluateAsync();
        await agent.SendAsync(agent.Sample(M.IisPoolUp, 0, 10, ("apppool", "Api")));
        await server.EvaluateAsync();
        var reopened = Assert.Single(await AlertsAsync(agent.DeviceId));
        Assert.Equal(id, reopened.GetProperty("id").GetGuid());
        Assert.Equal(2, reopened.GetProperty("occurrenceCount").GetInt32());
    }

    [Fact]
    public async Task Suppressed_devices_raise_no_new_alerts()
    {
        var agent = await server.EnrollAsync("alert-maintenance");
        await agent.HeartbeatAsync();
        var admin = await server.SignInAsync();
        await admin.PutAsync($"/api/v1/devices/{agent.DeviceId}", new { name = "alert-maintenance", type = "Server", enabled = true, suppressedUntil = server.Clock.GetUtcNow().AddHours(1) });
        await agent.SendAsync(agent.Sample(M.DiskUsage, 99, 0, ("disk", "/")));
        await server.EvaluateAsync();
        Assert.Empty(await AlertsAsync(agent.DeviceId));
    }

    [Fact]
    public async Task Missed_heartbeats_mark_the_device_offline_and_reconnection_recovers_it()
    {
        var agent = await server.EnrollAsync("alert-offline");
        await agent.HeartbeatAsync();
        await server.EvaluateAsync();
        var before = server.Clock.Offset;
        try
        {
            server.Clock.Offset += TimeSpan.FromSeconds(200);
            await server.EvaluateAsync();
            Assert.Equal(DeviceStatus.Offline, await server.DbAsync(db => db.Devices.Where(d => d.Id == agent.DeviceId).Select(d => d.Status).FirstAsync()));
            var offline = Assert.Single(await AlertsAsync(agent.DeviceId, "&open=true"));
            Assert.Contains("Device offline", Text(offline, "message"));

            server.Clock.Offset += TimeSpan.FromSeconds(1);
            await agent.HeartbeatAsync();
            await server.EvaluateAsync();
            Assert.Equal(DeviceStatus.Online, await server.DbAsync(db => db.Devices.Where(d => d.Id == agent.DeviceId).Select(d => d.Status).FirstAsync()));
            Assert.Empty(await AlertsAsync(agent.DeviceId, "&open=true"));
        }
        finally { server.Clock.Offset = before; }
    }

    [Fact]
    public async Task Stale_data_does_not_resolve_an_alert()
    {
        var agent = await server.EnrollAsync("alert-stale");
        await agent.HeartbeatAsync();
        await agent.SendAsync(agent.Sample(M.DiskUsage, 99, 0, ("disk", "/")));
        await server.EvaluateAsync();
        var before = server.Clock.Offset;
        try
        {
            server.Clock.Offset += TimeSpan.FromMinutes(20);
            await server.EvaluateAsync();
            Assert.Contains(await AlertsAsync(agent.DeviceId, "&open=true"), a => Text(a, "metric") == M.DiskUsage);
        }
        finally { server.Clock.Offset = before; }
    }

    [Fact]
    public async Task Disabling_a_rule_closes_its_open_alerts()
    {
        var agent = await server.EnrollAsync("alert-disable");
        await agent.HeartbeatAsync();
        var admin = await server.SignInAsync();
        var rule = new { name = "threads", metric = M.ThreadCount, @operator = "GreaterThan", warningThreshold = 10.0, forSeconds = 0, cooldownSeconds = 0, enabled = true, deviceId = agent.DeviceId };
        var id = (await admin.PostAsync("/api/v1/alert-rules", rule)).GetProperty("id").GetGuid();
        await agent.SendAsync(agent.Sample(M.ThreadCount, 50));
        await server.EvaluateAsync();
        Assert.Single(await AlertsAsync(agent.DeviceId, "&open=true"));
        await admin.PutAsync($"/api/v1/alert-rules/{id}", new { rule.name, rule.metric, rule.@operator, rule.warningThreshold, rule.forSeconds, rule.cooldownSeconds, enabled = false, rule.deviceId });
        await server.EvaluateAsync();
        Assert.Empty(await AlertsAsync(agent.DeviceId, "&open=true"));
    }
}

[Collection("server")]
public class NotificationTests(ServerFixture server)
{
    private sealed record Delivery(string Body, string? Signature);

    private static async Task<(WebApplication, string, List<Delivery>)> WebhookReceiverAsync()
    {
        var received = new List<Delivery>();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.MapPost("/hook", async (Microsoft.AspNetCore.Http.HttpRequest request) =>
        {
            using var reader = new StreamReader(request.Body);
            var body = await reader.ReadToEndAsync();
            lock (received) received.Add(new Delivery(body, request.Headers["X-NexusWatch-Signature"].FirstOrDefault()));
            return Microsoft.AspNetCore.Http.Results.Ok();
        });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return (app, address + "/hook", received);
    }

    private async Task DispatchAsync() => await server.InScopeAsync(s => s.GetRequiredService<NotificationService>().DispatchAsync(default));

    [Fact]
    public async Task Alerts_are_grouped_signed_and_followed_by_a_recovery_over_webhook_and_email()
    {
        var (receiver, url, deliveries) = await WebhookReceiverAsync();
        await using var _ = receiver;
        var admin = await server.SignInAsync();
        const string secret = "webhook-signing-secret";
        var hook = (await admin.PostAsync("/api/v1/notification-channels", new { name = "it-hook", type = "Webhook", enabled = true, target = url, secret, minimumSeverity = "Warning", sendRecovery = true, maxPerHour = 20 })).GetProperty("id").GetGuid();
        var mail = (await admin.PostAsync("/api/v1/notification-channels", new { name = "it-mail", type = "Email", enabled = true, target = "ops@test.local", minimumSeverity = "Critical", sendRecovery = true, maxPerHour = 20 })).GetProperty("id").GetGuid();
        var before = server.Clock.Offset;
        try
        {
            await server.DbAsync(async db => await db.NotificationHistory.ExecuteDeleteAsync());
            var agent = await server.EnrollAsync("notify");
            await agent.HeartbeatAsync();
            await agent.SendAsync(agent.Sample(M.DiskUsage, 99, 20, ("disk", "/a")), agent.Sample(M.DiskUsage, 98, 20, ("disk", "/b")));
            await server.EvaluateAsync();
            await DispatchAsync();
            Assert.Empty(deliveries); // still inside the grouping window

            server.Clock.Offset += TimeSpan.FromSeconds(20);
            await DispatchAsync();
            var grouped = Assert.Single(deliveries);
            using (var json = JsonDocument.Parse(grouped.Body))
                Assert.True(json.RootElement.GetProperty("notifications").GetArrayLength() >= 2);
            var expected = "sha256=" + Convert.ToHexString(HMACSHA256.HashData(System.Text.Encoding.UTF8.GetBytes(secret), System.Text.Encoding.UTF8.GetBytes(grouped.Body))).ToLowerInvariant();
            Assert.Equal(expected, grouped.Signature);
            Assert.Contains(server.Smtp.Messages, m => m.Contains("ops@test.local"));

            await agent.SendAsync(agent.Sample(M.DiskUsage, 10, 0, ("disk", "/a")), agent.Sample(M.DiskUsage, 10, 0, ("disk", "/b")));
            await server.EvaluateAsync();
            server.Clock.Offset += TimeSpan.FromSeconds(20);
            await DispatchAsync();
            Assert.Contains(deliveries, d => d.Body.Contains("RECOVERED"));
        }
        finally
        {
            server.Clock.Offset = before;
            await admin.StatusAsync(HttpMethod.Delete, $"/api/v1/notification-channels/{hook}");
            await admin.StatusAsync(HttpMethod.Delete, $"/api/v1/notification-channels/{mail}");
        }
    }

    [Fact]
    public async Task Rate_limited_messages_are_deferred_and_failures_retry_with_backoff()
    {
        var admin = await server.SignInAsync();
        var channel = new NotificationChannel { Name = "limited", Type = ChannelType.Webhook, Target = "http://127.0.0.1:1/none", MaxPerHour = 1 };
        await server.DbAsync(async db =>
        {
            db.NotificationChannels.Add(channel);
            db.NotificationHistory.Add(Row(channel.Id, NotificationStatus.Pending));
            return await db.SaveChangesAsync();
        });
        await DispatchAsync();
        var failed = await server.DbAsync(db => db.NotificationHistory.SingleAsync(n => n.ChannelId == channel.Id));
        Assert.Equal((NotificationStatus.Pending, 1), (failed.Status, failed.Attempts));
        Assert.True(failed.NextAttemptAt > server.Clock.GetUtcNow());
        Assert.NotNull(failed.Error);

        await server.DbAsync(async db =>
        {
            var sent = Row(channel.Id, NotificationStatus.Sent);
            sent.SentAt = server.Clock.GetUtcNow();
            db.NotificationHistory.Add(sent);
            db.NotificationHistory.Add(Row(channel.Id, NotificationStatus.Pending));
            return await db.SaveChangesAsync();
        });
        await DispatchAsync();
        var deferred = await server.DbAsync(db => db.NotificationHistory.Where(n => n.ChannelId == channel.Id && n.Status == NotificationStatus.Pending).ToListAsync());
        Assert.Contains(deferred, n => n.Error!.Contains("limit"));
        await admin.StatusAsync(HttpMethod.Delete, $"/api/v1/notification-channels/{channel.Id}");

        NotificationHistory Row(Guid id, NotificationStatus status) => new()
        {
            ChannelId = id, AlertId = Guid.NewGuid(), Status = status, Subject = "s", Body = "b",
            CreatedAt = server.Clock.GetUtcNow(), NextAttemptAt = server.Clock.GetUtcNow(),
        };
    }
}

[Collection("server")]
public class HistoryTests(ServerFixture server)
{
    private Task RollupAsync() => server.InScopeAsync(s => s.GetRequiredService<DataMaintenanceService>().RollupAsync(default));

    [Fact]
    public async Task Recent_history_is_read_from_stored_samples()
    {
        var agent = await server.EnrollAsync("history-raw");
        await agent.SendAsync(agent.Sample(M.CpuUsage, 10, 120), agent.Sample(M.CpuUsage, 30, 60), agent.Sample(M.CpuUsage, 50));
        var admin = await server.SignInAsync();
        var result = await admin.GetAsync($"/api/v1/metrics/history?deviceId={agent.DeviceId}&metric={M.CpuUsage}&range=1h");
        Assert.Equal("raw", result.GetProperty("source").GetString());
        var points = result.GetProperty("series")[0].GetProperty("points").EnumerateArray().ToList();
        Assert.Equal([10d, 30, 50], points.Select(p => p.GetProperty("avg").GetDouble()));
    }

    [Fact]
    public async Task Rollups_include_late_replayed_samples_without_double_counting()
    {
        var agent = await server.EnrollAsync("history-rollup");
        var hour = server.Clock.GetUtcNow().AddHours(-3);
        var bucket = new DateTimeOffset(hour.Year, hour.Month, hour.Day, hour.Hour, 0, 0, TimeSpan.Zero);
        MetricSampleDto At(int seconds, double value) => MetricSampleDto.Of(M.MemUsage, value, bucket.AddSeconds(seconds));

        await agent.SendAsync(At(10, 10), At(20, 20));
        await RollupAsync();
        await agent.SendAsync(At(30, 90), At(10, 10));
        await RollupAsync();
        await RollupAsync();

        var rollups = await server.DbAsync(db => db.MetricRollups.Where(r => r.DeviceId == agent.DeviceId).ToListAsync());
        foreach (var resolution in new[] { 300, 3600 })
        {
            var r = Assert.Single(rollups, x => x.ResolutionSeconds == resolution);
            Assert.Equal((3L, 120d, 10d, 90d), (r.Count, r.Sum, r.Min, r.Max));
        }
        var admin = await server.SignInAsync();
        var week = await admin.GetAsync($"/api/v1/metrics/history?deviceId={agent.DeviceId}&metric={M.MemUsage}&range=7d");
        Assert.Contains("rollup", week.GetProperty("source").GetString());
        Assert.Equal(40, week.GetProperty("series")[0].GetProperty("points")[0].GetProperty("avg").GetDouble(), 3);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(24, 300)]
    [InlineData(7 * 24, 300)]
    [InlineData(30 * 24, 3600)]
    public void The_query_plan_bounds_the_number_of_points(int hours, int resolution)
    {
        var now = DateTimeOffset.UtcNow;
        var (bucket, source) = HistoryService.Plan(now.AddHours(-hours), now, now, PlatformSettings.Default);
        Assert.Equal(resolution, source);
        Assert.True(hours * 3600.0 / bucket <= 720);
    }

    [Fact]
    public async Task Retention_removes_expired_raw_data_but_keeps_rollups()
    {
        var agent = await server.EnrollAsync("retention");
        await server.DbAsync(async db =>
        {
            var old = server.Clock.GetUtcNow().AddDays(-10);
            db.MetricSamples.Add(new MetricSample { DeviceId = agent.DeviceId, Metric = M.CpuUsage, Timestamp = old, Value = 1, ReceivedAt = old });
            db.MetricRollups.Add(new MetricRollup { DeviceId = agent.DeviceId, Metric = M.CpuUsage, ResolutionSeconds = 3600, BucketStart = old, Count = 1, Sum = 1 });
            return await db.SaveChangesAsync();
        });
        await agent.SendAsync(agent.Sample(M.CpuUsage, 2));
        await server.InScopeAsync(s => s.GetRequiredService<DataMaintenanceService>().ApplyRetentionAsync(default));
        Assert.Equal(1, await server.DbAsync(db => db.MetricSamples.CountAsync(s => s.DeviceId == agent.DeviceId)));
        Assert.Equal(1, await server.DbAsync(db => db.MetricRollups.CountAsync(s => s.DeviceId == agent.DeviceId)));
    }

    [Fact]
    public async Task Retention_cannot_be_set_to_keep_raw_data_indefinitely()
    {
        var admin = await server.SignInAsync();
        Assert.Equal(HttpStatusCode.BadRequest, await admin.StatusAsync(HttpMethod.Put, "/api/v1/settings", new { rawRetentionDays = 100000 }));
    }

    [Fact]
    public async Task Availability_capacity_and_overview_are_computed_from_stored_data()
    {
        var agent = await server.EnrollAsync("analytics", "windows");
        await agent.HeartbeatAsync();
        await agent.SendAsync(
            agent.Sample(M.ServiceUp, 1, 30, ("service", "W3SVC")), agent.Sample(M.ServiceUp, 0, 20, ("service", "W3SVC")),
            agent.Sample(M.MemTotal, 1000), agent.Sample(M.MemUsed, 250),
            agent.Sample(M.DiskTotal, 500, 0, ("disk", "C:")), agent.Sample(M.DiskUsed, 100, 0, ("disk", "C:")));
        await server.EvaluateAsync();
        var admin = await server.SignInAsync();
        var availability = await admin.GetAsync($"/api/v1/analytics/availability?metric=service.up&deviceId={agent.DeviceId}&range=1h");
        Assert.Equal(50, availability.GetProperty("items")[0].GetProperty("availabilityPercent").GetDouble());
        var overview = await admin.GetAsync($"/api/v1/overview?deviceId={agent.DeviceId}");
        Assert.Equal(25, overview.GetProperty("memoryPercent").GetProperty("value").GetDouble());
        Assert.Equal(20, overview.GetProperty("storagePercent").GetProperty("value").GetDouble());
        Assert.Equal(JsonValueKind.Null, overview.GetProperty("cpuPercent").ValueKind); // never reported, so never zero
        var disks = await admin.GetAsync($"/api/v1/capacity/disks?deviceId={agent.DeviceId}");
        Assert.Equal("InsufficientData", disks[0].GetProperty("forecast").GetProperty("confidence").GetString());
    }
}

[Collection("server")]
public class RealtimeAndAgentTests(ServerFixture server)
{
    private async Task<HubConnection> HubAsync(Api api)
    {
        var connection = new HubConnectionBuilder().WithUrl(new Uri(server.Server.BaseAddress, "/hubs/monitoring"), o =>
        {
            o.Transports = HttpTransportType.LongPolling;
            o.HttpMessageHandlerFactory = _ => new CookieContainerHandler(api.Cookies) { InnerHandler = server.Server.CreateHandler() };
        }).Build();
        await connection.StartAsync();
        return connection;
    }

    [Fact]
    public async Task The_hub_requires_a_signed_in_user() => await Assert.ThrowsAnyAsync<Exception>(() => HubAsync(server.Anonymous()));

    [Fact]
    public async Task Metric_and_alert_changes_are_pushed_to_subscribers()
    {
        var agent = await server.EnrollAsync("realtime");
        await agent.HeartbeatAsync();
        await using var hub = await HubAsync(await server.SignInAsync());
        var metrics = new TaskCompletionSource<JsonElement>();
        var alerts = new TaskCompletionSource<JsonElement>();
        hub.On<JsonElement>("deviceMetrics", m => { if (m.GetProperty("deviceId").GetGuid() == agent.DeviceId) metrics.TrySetResult(m); });
        hub.On<JsonElement>("alertChanged", a => { if (a.GetProperty("deviceId").GetGuid() == agent.DeviceId) alerts.TrySetResult(a); });
        await hub.InvokeAsync("WatchDevice", agent.DeviceId);

        await agent.SendAsync(agent.Sample(M.DiskUsage, 97, 0, ("disk", "/")));
        var pushed = await metrics.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(97, pushed.GetProperty("samples")[0].GetProperty("value").GetDouble());

        await server.EvaluateAsync();
        var alert = await alerts.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal("Critical", alert.GetProperty("severity").GetString());
    }

    /// <summary>Lets a test cut the network between the agent and the server.</summary>
    private sealed class Cable : DelegatingHandler
    {
        public bool Unplugged;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Unplugged ? throw new HttpRequestException("connection refused") : base.SendAsync(request, ct);
    }

    private sealed class PlainProtector : ICredentialProtector
    {
        public byte[] Protect(byte[] data) => data;
        public byte[] Unprotect(byte[] data) => data;
    }

    private sealed class CountingCollector : ICollector
    {
        private int _value;
        public string Name => "counting";
        public Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken ct)
        {
            var result = new CollectionResult();
            result.Add(M.CpuUsage, ++_value, DateTimeOffset.UtcNow);
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task The_real_agent_pipeline_registers_buffers_through_an_outage_and_delivers_everything_once()
    {
        var directory = Directory.CreateTempSubdirectory("nexuswatch-e2e-").FullName;
        try
        {
            var admin = await server.SignInAsync();
            var token = (await admin.PostAsync("/api/v1/agents/enrollment-tokens", new { description = "e2e", validHours = 1 })).GetProperty("token").GetString()!;
            var cable = new Cable();
            var session = new AgentSession(new FileCredentialStore(directory, new PlainProtector()));
            var client = new ServerClient(server.CreateDefaultClient(cable), session, NullLogger<ServerClient>.Instance);
            session.Update(await client.RegisterAsync(new RegisterRequest(token, "e2e-host", "linux", "1.0.0", "linux", []), default));

            var options = Options.Create(new AgentOptions());
            var runner = new CollectionRunner([new CountingCollector()], new AgentState(options), options, TimeProvider.System, NullLogger<CollectionRunner>.Instance);
            var buffer = new DiskBuffer(Path.Combine(directory, "buffer"), 100, 10_000_000);
            var delivery = new DeliveryService(buffer, client, session, NullLogger<DeliveryService>.Instance);

            async Task CollectAsync()
            {
                foreach (var batch in await runner.CollectAsync(default)) buffer.Enqueue(batch);
            }

            await CollectAsync();
            await delivery.DeliverNextAsync(default);
            cable.Unplugged = true;
            for (var i = 0; i < 4; i++) { await CollectAsync(); await delivery.DeliverNextAsync(default); }
            Assert.Equal(4, buffer.Count);

            // Restart the agent while disconnected: identity and data come back from disk.
            var restarted = new DiskBuffer(Path.Combine(directory, "buffer"), 100, 10_000_000);
            Assert.Equal(4, restarted.Count);
            Assert.Equal(session.Identity, new FileCredentialStore(directory, new PlainProtector()).Load());

            cable.Unplugged = false;
            var duplicate = restarted.Peek()!.Value.Batch;
            await client.PublishAsync(duplicate, default); // delivered, but the acknowledgement is "lost"
            var resumed = new DeliveryService(restarted, client, session, NullLogger<DeliveryService>.Instance);
            while (restarted.Count > 0) await resumed.DeliverNextAsync(default);
            await client.HeartbeatAsync(new HeartbeatRequest("1.0.0", DateTimeOffset.UtcNow, 0, 0, null, [], []), default);

            var values = await server.DbAsync(db => db.MetricSamples.Where(s => s.DeviceId == session.Identity!.DeviceId)
                .OrderBy(s => s.Timestamp).Select(s => s.Value).ToListAsync());
            Assert.Equal([1d, 2, 3, 4, 5], values);
        }
        finally { Directory.Delete(directory, true); }
    }
}
