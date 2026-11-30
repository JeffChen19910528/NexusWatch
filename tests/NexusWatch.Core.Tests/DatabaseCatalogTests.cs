using NexusWatch.Core;

namespace NexusWatch.Core.Tests;

public class DatabaseCatalogTests
{
    [Theory]
    [InlineData("MSSQLSERVER", "SQL Server", null)]
    [InlineData("MSSQL$SQLEXPRESS", "SQL Server", "SQLEXPRESS")]
    [InlineData("mssql-server.service", "SQL Server", null)]
    [InlineData("postgresql-x64-17", "PostgreSQL", "17")]
    [InlineData("postgresql-16.service", "PostgreSQL", "16")]
    [InlineData("postgresql@17-main.service", "PostgreSQL", "17-main")]
    [InlineData("MySQL80", "MySQL", "80")]
    [InlineData("mysqld.service", "MySQL", null)]
    [InlineData("MariaDB", "MariaDB", null)]
    [InlineData("MongoDB", "MongoDB", null)]
    [InlineData("mongod.service", "MongoDB", null)]
    [InlineData("redis-server.service", "Redis", null)]
    [InlineData("redis@cache.service", "Redis", "cache")]
    [InlineData("OracleServiceXE", "Oracle", "XE")]
    public void Recognises_database_engine_services(string service, string engine, string? instance)
    {
        var found = DatabaseCatalog.Identify(service);
        Assert.Equal((engine, instance), (found?.Engine, found?.Instance));
        Assert.Matches("(?i)" + DatabaseCatalog.CandidatePattern, service); // the database pre-filter must not drop it
    }

    [Theory]
    [InlineData("SQLWriter")]
    [InlineData("SQLBrowser")]
    [InlineData("SQLSERVERAGENT")]
    [InlineData("SQLAgent$SQLEXPRESS")]
    [InlineData("MSSQLFDLauncher")]
    [InlineData("SQLTELEMETRY")]
    [InlineData("MySQLRouter")]
    [InlineData("mysql-exporter.service")]
    [InlineData("postgresql-exporter.service")]
    [InlineData("redis-sentinel.service")]
    [InlineData("OracleOraDB19Home1TNSListener")]
    [InlineData("nginx.service")]
    public void Helpers_and_unrelated_services_are_not_databases(string service) =>
        Assert.Null(DatabaseCatalog.Identify(service));

    [Fact]
    public void The_debian_umbrella_unit_is_ignored_when_cluster_units_exist()
    {
        var found = DatabaseCatalog.Detect(["postgresql.service", "postgresql@17-main.service"]);
        Assert.Equal("postgresql@17-main.service", Assert.Single(found).ServiceName);
        Assert.Single(DatabaseCatalog.Detect(["postgresql.service"]));
    }
}
