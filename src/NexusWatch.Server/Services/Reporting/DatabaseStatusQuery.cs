using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;

namespace NexusWatch.Server.Services;

/// <summary>Up, Down or Unknown. Unknown covers stale data: an old "running" is never reported as current.</summary>
public enum DatabaseState { Up, Down, Unknown }

public sealed record DatabaseInstanceStatus(
    Guid DeviceId, string DeviceName, string Engine, string? Instance, string ServiceName, string DisplayName,
    DatabaseState State, string ServiceState, string? Detail, bool Stale, bool Watched, DateTimeOffset CollectedAt, DateTimeOffset? LastRunningAt);

public sealed record DatabaseEndpointStatus(
    Guid ProbeId, Guid DeviceId, string DeviceName, string Name, string Engine, string Target, int? Port,
    DatabaseState State, bool Stale, double? ResponseMs, string? Message, DateTimeOffset? CheckedAt);

/// <summary>NexusWatch's own PostgreSQL database. A figure the account may not read is null, with the reason.</summary>
public sealed record PlatformDatabaseStatus(
    string Engine, string Name, string? Version, long? SizeBytes, int? Connections, int? MaxConnections,
    DateTimeOffset? StartedAt, string? Diagnostic);

public sealed record DatabaseSummary(int Total, int Up, int Down, int Unknown);

public sealed record DatabaseOverview(
    DateTimeOffset GeneratedAt, DatabaseSummary Summary, PlatformDatabaseStatus? Platform,
    List<DatabaseInstanceStatus> Instances, List<DatabaseEndpointStatus> Endpoints);

/// <summary>
/// Everything known about databases, assembled from data that is already collected: the services agents report
/// and the endpoint checks that are configured. It needs no database credentials and queries no monitored database.
/// </summary>
public sealed class DatabaseStatusQuery(NexusDbContext db, SettingsService settingsService, TimeProvider clock, ILogger<DatabaseStatusQuery> logger)
{
    private sealed class PlatformRow
    {
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public long SizeBytes { get; set; }
        public int Connections { get; set; }
        public int MaxConnections { get; set; }
        public DateTimeOffset StartedAt { get; set; }
    }

    public async Task<DatabaseOverview> GetAsync(string? environment, Guid? groupId, Guid? deviceId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var staleAfter = TimeSpan.FromSeconds((await settingsService.GetAsync(ct)).StaleDataSeconds);
        var devices = db.Devices.AsNoTracking().Filter(environment, groupId, deviceId).Where(d => d.Enabled);

        var instances = await InstancesAsync(devices, now, staleAfter, ct);
        var endpoints = await EndpointsAsync(devices, now, staleAfter, ct);
        // The platform database belongs to no monitored device, so a device scope excludes it.
        var scoped = !string.IsNullOrEmpty(environment) || groupId is not null || deviceId is not null;
        var states = instances.Select(i => i.State).Concat(endpoints.Select(e => e.State)).ToList();

        return new DatabaseOverview(now,
            new DatabaseSummary(states.Count, states.Count(s => s == DatabaseState.Up), states.Count(s => s == DatabaseState.Down),
                states.Count(s => s == DatabaseState.Unknown)),
            scoped ? null : await PlatformAsync(ct), instances, endpoints);
    }

    private async Task<List<DatabaseInstanceStatus>> InstancesAsync(
        IQueryable<MonitoredDevice> devices, DateTimeOffset now, TimeSpan staleAfter, CancellationToken ct)
    {
        var candidates = await (from s in db.MonitoredServices.AsNoTracking()
                                join d in devices on s.DeviceId equals d.Id
                                where Regex.IsMatch(s.Name, DatabaseCatalog.CandidatePattern, RegexOptions.IgnoreCase)
                                select new { Service = s, DeviceName = d.Name, DeviceStatus = d.Status }).ToListAsync(ct);

        return candidates.GroupBy(c => c.Service.DeviceId).SelectMany(host =>
            {
                var byName = host.ToDictionary(c => c.Service.Name);
                return DatabaseCatalog.Detect(byName.Keys).Select(found =>
                {
                    var row = byName[found.ServiceName];
                    var s = row.Service;
                    var stale = row.DeviceStatus == DeviceStatus.Offline || now - s.CollectedAt > staleAfter;
                    var state = stale ? DatabaseState.Unknown : s.State switch
                    {
                        NexusWatch.Contracts.ServiceState.Running => DatabaseState.Up,
                        NexusWatch.Contracts.ServiceState.Stopped or NexusWatch.Contracts.ServiceState.Failed => DatabaseState.Down,
                        _ => DatabaseState.Unknown,
                    };
                    return new DatabaseInstanceStatus(s.DeviceId, row.DeviceName, found.Engine, found.Instance, s.Name, s.DisplayName,
                        state, s.State.ToString(), s.Detail, stale, s.IsWatched, s.CollectedAt, s.LastRunningAt);
                });
            })
            // Problems first, so they are visible without scrolling.
            .OrderBy(i => Order(i.State)).ThenBy(i => i.DeviceName).ThenBy(i => i.Engine).ThenBy(i => i.ServiceName).ToList();
    }

    private async Task<List<DatabaseEndpointStatus>> EndpointsAsync(
        IQueryable<MonitoredDevice> devices, DateTimeOffset now, TimeSpan staleAfter, CancellationToken ct)
    {
        var ports = DatabaseCatalog.DefaultPorts.Keys.ToArray();
        var probes = await (from p in db.Probes.AsNoTracking()
                            join d in devices on p.DeviceId equals d.Id
                            where p.Enabled && (p.Type == ProbeType.SqlServer
                                                || (p.Type == ProbeType.Tcp && p.Port != null && ports.Contains(p.Port.Value)))
                            select new { Probe = p, DeviceName = d.Name }).ToListAsync(ct);

        return probes.Select(row =>
            {
                var p = row.Probe;
                // A check with a long interval is not stale just because it has not run again yet.
                var allowed = TimeSpan.FromSeconds(Math.Max(staleAfter.TotalSeconds, p.IntervalSeconds * 2 + 60));
                var stale = p.LastRun is { } run && now - run > allowed;
                var state = stale || p.LastUp is null ? DatabaseState.Unknown : p.LastUp.Value ? DatabaseState.Up : DatabaseState.Down;
                var engine = p.Type == ProbeType.SqlServer ? "SQL Server" : DatabaseCatalog.DefaultPorts[p.Port!.Value];
                return new DatabaseEndpointStatus(p.Id, p.DeviceId, row.DeviceName, p.Name, engine, p.Target, p.Port,
                    state, stale, p.LastResponseMs, p.LastMessage, p.LastRun);
            })
            .OrderBy(e => Order(e.State)).ThenBy(e => e.DeviceName).ThenBy(e => e.Name).ToList();
    }

    private static int Order(DatabaseState state) => state switch { DatabaseState.Down => 0, DatabaseState.Unknown => 1, _ => 2 };

    private async Task<PlatformDatabaseStatus> PlatformAsync(CancellationToken ct)
    {
        try
        {
            var row = (await db.Database.SqlQuery<PlatformRow>(
                $"""
                SELECT current_database()::text AS "Name",
                       current_setting('server_version') AS "Version",
                       pg_database_size(current_database()) AS "SizeBytes",
                       (SELECT count(*)::int FROM pg_stat_activity WHERE datname = current_database()) AS "Connections",
                       current_setting('max_connections')::int AS "MaxConnections",
                       pg_postmaster_start_time() AS "StartedAt"
                """).ToListAsync(ct)).Single();
            return new PlatformDatabaseStatus("PostgreSQL", row.Name, row.Version, row.SizeBytes, row.Connections,
                row.MaxConnections, row.StartedAt, null);
        }
        catch (Npgsql.PostgresException ex)
        {
            // A managed or locked-down server may not allow these functions. Say so instead of inventing figures.
            logger.LogWarning("Platform database statistics are unavailable: {Reason}", Redactor.Redact(ex.MessageText));
            return new PlatformDatabaseStatus("PostgreSQL", db.Database.GetDbConnection().Database, null, null, null, null, null,
                Redactor.Redact(ex.MessageText));
        }
    }
}
