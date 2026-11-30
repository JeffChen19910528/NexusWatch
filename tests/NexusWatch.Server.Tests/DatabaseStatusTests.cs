using System.Text.Json;
using NexusWatch.Contracts;

namespace NexusWatch.Server.Tests;

/// <summary>Its own database: the assertions count every database the platform knows about.</summary>
public class DatabaseStatusTests(ServerFixture server) : IClassFixture<ServerFixture>
{
    private static JsonElement[] Items(JsonElement root, string name) => root.GetProperty(name).EnumerateArray().ToArray();
    private static string Text(JsonElement e, string name) => e.GetProperty(name).GetString()!;

    [Fact]
    public async Task Databases_appear_automatically_and_stale_data_is_never_reported_as_up()
    {
        var admin = await server.SignInAsync();

        // Before anything is monitored only the platform's own database is known, with figures read from PostgreSQL.
        var empty = await admin.GetAsync("/api/v1/databases");
        Assert.Equal(0, empty.GetProperty("summary").GetProperty("total").GetInt32());
        var platform = empty.GetProperty("platform");
        Assert.StartsWith("17", Text(platform, "version"));
        Assert.True(platform.GetProperty("sizeBytes").GetInt64() > 1_000_000);
        Assert.True(platform.GetProperty("connections").GetInt32() >= 1);
        Assert.Equal(JsonValueKind.Null, platform.GetProperty("diagnostic").ValueKind);

        var agent = await server.EnrollAsync("db-host", "windows");
        await agent.HeartbeatAsync();
        await agent.SendBatchAsync(new MetricBatchRequest([], new InventoryDto
        {
            CollectedAt = server.Clock.GetUtcNow(),
            Services =
            [
                new ServiceDto("MSSQL$SQLEXPRESS", "SQL Server (SQLEXPRESS)", ServiceState.Running, "Auto", null),
                new ServiceDto("postgresql-x64-17", "PostgreSQL 17", ServiceState.Stopped, "Auto", null),
                new ServiceDto("SQLWriter", "SQL Server VSS Writer", ServiceState.Running, "Auto", null),
                new ServiceDto("Spooler", "Print", ServiceState.Running, "Auto", null),
            ],
        }));
        await server.EvaluateAsync();

        // A TCP check on a database port counts; one on another port does not. Port 1433 is not listened on here.
        object Check(string name, int port) => new
        {
            deviceId = agent.DeviceId, name, type = "Tcp", target = "127.0.0.1", port, intervalSeconds = 60, timeoutMs = 500, retries = 0, enabled = true,
        };
        await admin.PostAsync("/api/v1/network/probes", Check("pg-port", 5432));
        await admin.PostAsync("/api/v1/network/probes", Check("web-port", 8080));

        var found = await admin.GetAsync("/api/v1/databases");
        var instances = Items(found, "instances");
        Assert.Equal(["postgresql-x64-17", "MSSQL$SQLEXPRESS"], instances.Select(i => Text(i, "serviceName")));
        Assert.Equal(["Down", "Up"], instances.Select(i => Text(i, "state")));
        Assert.Equal("SQLEXPRESS", Text(instances[1], "instance"));
        var check = Assert.Single(Items(found, "endpoints"));
        Assert.Equal(("pg-port", "PostgreSQL", "Unknown"), (Text(check, "name"), Text(check, "engine"), Text(check, "state")));
        Assert.Equal(3, found.GetProperty("summary").GetProperty("total").GetInt32());

        // A scope limits the list to its devices and leaves out the platform database.
        var scoped = await admin.GetAsync($"/api/v1/databases?deviceId={Guid.NewGuid()}");
        Assert.Empty(Items(scoped, "instances"));
        Assert.Equal(JsonValueKind.Null, scoped.GetProperty("platform").ValueKind);

        // Once the data is old, "running" and "stopped" both become unknown.
        server.Clock.Offset += TimeSpan.FromHours(1);
        var stale = Items(await admin.GetAsync("/api/v1/databases"), "instances");
        Assert.All(stale, i => Assert.Equal(("Unknown", true), (Text(i, "state"), i.GetProperty("stale").GetBoolean())));
    }

    [Fact]
    public async Task Database_status_requires_a_signed_in_user() =>
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized,
            await server.Anonymous().StatusAsync(HttpMethod.Get, "/api/v1/databases"));
}
