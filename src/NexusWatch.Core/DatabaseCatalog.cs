using System.Text.RegularExpressions;

namespace NexusWatch.Core;

/// <summary>A database engine instance recognised from an operating system service.</summary>
/// <param name="Instance">The instance, version or cluster the name carries; null when it carries none.</param>
public sealed record DatabaseService(string ServiceName, string Engine, string? Instance);

/// <summary>
/// Recognises database engines among Windows and systemd services. Only the engine's own service counts:
/// agents, writers, browsers and other helpers are not databases. To support another engine, add a pattern.
/// </summary>
public static class DatabaseCatalog
{
    /// <summary>A cheap pre-filter, valid in .NET and PostgreSQL, covering every pattern below.</summary>
    public const string CandidatePattern = "^(mssql|postgresql|mysql|mariadb|mongo|redis|oracle)";

    private static readonly (string Engine, Regex Pattern)[] Engines =
    [
        ("SQL Server", Pattern(@"^(?:MSSQLSERVER|MSSQL\$(?<instance>.+)|mssql-server)$")),
        ("PostgreSQL", Pattern(@"^postgresql(?:-x64)?(?:-(?<instance>\d+(?:\.\d+)?))?$|^postgresql@(?<instance>.+)$")),
        ("MySQL", Pattern(@"^(?:mysql(?<instance>\d+)?|mysqld|mysql@(?<instance>.+))$")),
        ("MariaDB", Pattern(@"^mariadb(?:@(?<instance>.+))?$")),
        ("MongoDB", Pattern(@"^(?:mongodb|mongod)$")),
        ("Redis", Pattern(@"^redis(?:-server)?(?:@(?<instance>.+))?$")),
        ("Oracle", Pattern(@"^(?:OracleService(?<instance>.+)|oracle-(?<instance>(?:xe|free|database).*))$")),
    ];

    /// <summary>TCP ports whose checks are shown as database endpoints.</summary>
    public static readonly IReadOnlyDictionary<int, string> DefaultPorts = new Dictionary<int, string>
    {
        [1433] = "SQL Server", [1521] = "Oracle", [3306] = "MySQL", [5432] = "PostgreSQL", [6379] = "Redis", [27017] = "MongoDB",
    };

    public static DatabaseService? Identify(string serviceName)
    {
        var name = serviceName.EndsWith(".service", StringComparison.Ordinal) ? serviceName[..^".service".Length] : serviceName;
        foreach (var (engine, pattern) in Engines)
        {
            var match = pattern.Match(name);
            if (!match.Success) continue;
            var instance = match.Groups["instance"];
            return new DatabaseService(serviceName, engine, instance.Success ? instance.Value : null);
        }
        return null;
    }

    /// <summary>The database services of one host.</summary>
    public static List<DatabaseService> Detect(IEnumerable<string> serviceNames)
    {
        var found = serviceNames.Select(Identify).OfType<DatabaseService>().ToList();
        // Debian and Ubuntu add postgresql.service, an umbrella that stays "active" even when every cluster
        // is stopped. Where cluster units exist, only they say anything about the database.
        if (found.Any(d => d.ServiceName.StartsWith("postgresql@", StringComparison.Ordinal)))
            found.RemoveAll(d => d.ServiceName == "postgresql.service");
        return found;
    }

    private static Regex Pattern(string expression) =>
        new(expression, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
}
