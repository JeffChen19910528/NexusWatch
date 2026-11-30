using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NexusWatch.Contracts;
using NexusWatch.Monitoring;
using NexusWatch.Server.Data;
using Npgsql;

namespace NexusWatch.Server.Tests;

[Collection("server")]
public class MigrationTests(ServerFixture server)
{
    [Fact]
    public async Task Migrations_apply_revert_and_reapply_on_an_empty_database_and_match_the_model()
    {
        _ = server.Services; // ensure the server (and its container) is running
        var name = "migration_" + Guid.NewGuid().ToString("N");
        await using (var admin = new NpgsqlConnection(server.ConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE {name}", admin);
            await create.ExecuteNonQueryAsync();
        }
        var connection = new NpgsqlConnectionStringBuilder(server.ConnectionString) { Database = name }.ConnectionString;
        await using var db = new NexusDbContext(new DbContextOptionsBuilder<NexusDbContext>().UseNpgsql(connection).Options);

        await db.Database.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges(), "The model changed without a migration.");
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        var tables = await db.Database.SqlQueryRaw<string>("SELECT tablename AS \"Value\" FROM pg_tables WHERE schemaname='public'").ToListAsync();
        string[] required =
        [
            "Users", "Roles", "Permissions", "MonitoredDevices", "DeviceGroups", "DeviceTags", "MonitoringAgents", "AgentCredentials",
            "MetricDefinitions", "MetricSamples", "AlertRules", "Alerts", "AlertAcknowledgments", "NotificationChannels",
            "NotificationHistory", "IISWebsites", "IISApplicationPools", "VirtualMachines", "Hypervisors", "NetworkInterfaces",
            "NetworkDevices", "MonitoredServices", "AuditLogs", "DashboardLayouts", "SystemSettings",
        ];
        Assert.Empty(required.Except(tables));

        await db.GetService<IMigrator>().MigrateAsync("0");
        await db.Database.MigrateAsync();
    }

    [Fact]
    public async Task Time_range_queries_use_the_composite_index()
    {
        var plan = await server.DbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SET LOCAL enable_seqscan = off");
            return await db.Database.SqlQueryRaw<string>(
                "EXPLAIN SELECT \"Value\" FROM \"MetricSamples\" WHERE \"DeviceId\"='00000000-0000-0000-0000-000000000001' AND \"Metric\"='cpu.usage_percent' AND \"DimensionKey\"='' AND \"Timestamp\" > now() - interval '1 hour'").ToListAsync();
        });
        Assert.Contains(plan, line => line.Contains("PK_MetricSamples"));
    }

    [Fact]
    public async Task Health_endpoints_report_liveness_and_readiness()
    {
        var client = server.Anonymous().Http;
        Assert.Equal("Healthy", await client.GetStringAsync("/health/live"));
        Assert.Equal("Healthy", await client.GetStringAsync("/health/ready"));
    }
}

/// <summary>SNMP against a real net-snmp agent running in a container (a protocol test, not network hardware acceptance).</summary>
public class SnmpIntegrationTests : IAsyncLifetime
{
    private IContainer _container = null!;
    private DotNet.Testcontainers.Images.IFutureDockerImage _image = null!;
    private const string AuthPassword = "auth-pass-123456";
    private const string PrivacyPassword = "priv-pass-123456";

    public async Task InitializeAsync()
    {
        _image = new ImageFromDockerfileBuilder()
            .WithDockerfileDirectory(Path.Combine(AppContext.BaseDirectory, "fixtures", "snmpd")).WithDockerfile("Dockerfile").WithCleanUp(false).Build();
        await _image.CreateAsync();
        _container = new ContainerBuilder(_image).WithPortBinding("161/udp", true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("NET-SNMP version")).Build();
        await _container.StartAsync();
    }

    public async Task DisposeAsync() => await _container.DisposeAsync();

    private SnmpTarget Target(string version = "v3", string auth = AuthPassword) => new("127.0.0.1", _container.GetMappedPublicPort("161/udp"),
        version, version == "v2c", "nwmonitor", "SHA256", auth, "AES", PrivacyPassword, "nwcommunity", 3000, 2);

    [Fact]
    public async Task Version_3_authenticated_and_encrypted_reads_system_and_interface_tables()
    {
        var client = new SnmpClient();
        var first = await client.ReadAsync(Target(), default);
        Assert.Contains("Linux", first.SystemDescription);
        Assert.True(first.UptimeSeconds > 0);
        var eth = Assert.Single(first.Interfaces, i => i.Name == "eth0");
        Assert.True(eth.Up);
        Assert.True(eth.HighCapacityCounters);
        await Task.Delay(1100);
        var samples = SnmpRates.ToSamples(await client.ReadAsync(Target(), default), first);
        Assert.Contains(samples, s => s.Metric == M.SnmpIfRxBps && s.Dimensions!["interface"] == "eth0");
    }

    [Fact]
    public async Task Legacy_v2c_works_when_explicitly_enabled()
    {
        var snapshot = await new SnmpClient().ReadAsync(Target("v2c"), default);
        Assert.NotEmpty(snapshot.Interfaces);
    }

    [Fact]
    public async Task A_wrong_v3_password_fails()
    {
        await Assert.ThrowsAsync<SnmpException>(() => new SnmpClient().ReadAsync(Target(auth: "wrong-password-000"), default));
    }
}

/// <summary>vSphere adapter against VMware's vcsim API simulator. It does not replace acceptance on real vCenter/ESXi.</summary>
public class VcsimIntegrationTests : IAsyncLifetime
{
    private readonly IContainer _container = new ContainerBuilder("vmware/vcsim:latest")
        .WithCommand("-l", "0.0.0.0:8989").WithPortBinding(8989, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("export GOVC_URL")).Build();

    public Task InitializeAsync() => _container.StartAsync();
    public async Task DisposeAsync() => await _container.DisposeAsync();

    private string Endpoint => $"https://localhost:{_container.GetMappedPublicPort(8989)}";

    private async Task<string> ThumbprintAsync()
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("localhost", _container.GetMappedPublicPort(8989));
        string? thumbprint = null;
        await using var tls = new SslStream(tcp.GetStream(), false, (_, certificate, _, _) =>
        {
            thumbprint = certificate!.GetCertHashString(HashAlgorithmName.SHA256);
            return true; // only used to read the simulator's certificate
        });
        await tls.AuthenticateAsClientAsync("localhost");
        return thumbprint!;
    }

    [Fact]
    public async Task An_untrusted_certificate_is_refused_unless_pinned()
    {
        var refused = await new VSphereProvider().CollectAsync(new HypervisorConnection("sim", Endpoint, "user", "pass", null), default);
        Assert.False(refused.Connected);
        Assert.Contains("TLS", refused.Diagnostic);
        var wrongPin = await new VSphereProvider().CollectAsync(new HypervisorConnection("sim", Endpoint, "user", "pass", new string('0', 64)), default);
        Assert.False(wrongPin.Connected);
    }

    [Fact]
    public async Task Reads_hosts_and_virtual_machines_from_the_simulator()
    {
        var result = await new VSphereProvider().CollectAsync(new HypervisorConnection("sim", Endpoint, "user", "pass", await ThumbprintAsync()), default);
        Assert.True(result.Connected, result.Diagnostic);
        Assert.NotEmpty(result.VirtualMachines);
        Assert.NotNull(result.HostMemoryBytes);
        Assert.All(result.VirtualMachines, v =>
        {
            Assert.NotEmpty(v.Name);
            Assert.NotNull(v.AllocatedVcpu);
            Assert.NotNull(v.AllocatedMemoryBytes);
        });
        Assert.Contains(result.VirtualMachines, v => v.VirtualDiskCapacityBytes > 0);
    }
}
