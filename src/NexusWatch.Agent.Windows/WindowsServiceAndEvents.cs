using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.Runtime.InteropServices;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Windows;

public sealed record RawWindowsService(string Name, string DisplayName, string State, string StartMode, uint ExitCode);

public interface IWindowsServiceSource
{
    List<RawWindowsService> Read();
}

/// <summary>Read-only WMI query; it needs no administrator rights and can never start or stop anything.</summary>
public sealed class WmiServiceSource : IWindowsServiceSource
{
    public List<RawWindowsService> Read() =>
        Wmi.Query("SELECT Name, DisplayName, State, StartMode, ExitCode FROM Win32_Service")
            .Select(s => new RawWindowsService((string)s["Name"]!, s["DisplayName"] as string ?? (string)s["Name"]!,
                s["State"] as string ?? "Unknown", s["StartMode"] as string ?? "Unknown", Convert.ToUInt32(s["ExitCode"] ?? 0u)))
            .ToList();
}

public sealed class WindowsServiceCollector(IWindowsServiceSource source, TimeProvider clock) : IServiceMetricsCollector
{
    private const uint NeverStarted = 1077;
    public string Name => "services";
    public TimeSpan? MinimumInterval => TimeSpan.FromSeconds(25);

    /// <summary>Windows has no "failed" state; a stopped service with a real error exit code is reported as failed.</summary>
    public static ServiceState ToState(RawWindowsService s) => s.State switch
    {
        "Running" => ServiceState.Running,
        "Stopped" => s.ExitCode is 0 or NeverStarted ? ServiceState.Stopped : ServiceState.Failed,
        _ => ServiceState.Other,
    };

    public Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken cancellationToken)
    {
        var services = source.Read()
            .Select(s => new ServiceDto(s.Name, s.DisplayName, ToState(s), s.StartMode,
                s.ExitCode is 0 or NeverStarted ? s.State : $"{s.State} (exit code {s.ExitCode})"))
            .ToList();
        var at = clock.GetUtcNow();
        var result = new CollectionResult { Inventory = new InventoryDto { Services = services } };
        var byName = services.ToLookup(s => s.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var watched in context.Policy.WatchedServices)
        {
            var match = byName[watched].FirstOrDefault();
            result.Add(M.ServiceUp, match?.State == ServiceState.Running ? 1 : 0, at, ("service", watched));
        }
        return Task.FromResult(result);
    }
}

public sealed class WindowsEventCollector(TimeProvider clock) : ISystemMetricsCollector
{
    private const int MaxPerLog = 100;
    private DateTimeOffset? _since;
    public string Name => "events";
    public TimeSpan? MinimumInterval => TimeSpan.FromSeconds(55);

    /// <summary>When the publisher's message template is missing, the event's own values still say what happened.</summary>
    private static string Raw(EventRecord record, string reason)
    {
        var values = string.Join(" | ", record.Properties.Select(p => p.Value?.ToString()).Where(v => !string.IsNullOrWhiteSpace(v)));
        return values.Length == 0 ? $"Event {record.Id} ({reason})" : $"Event {record.Id} ({reason}): {values}";
    }

    public Task<CollectionResult> CollectAsync(CollectionContext context, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var since = _since ?? now.AddHours(-1);
        var events = new List<DeviceEventDto>();
        var result = new CollectionResult();
        foreach (var log in new[] { "System", "Application" })
        {
            try
            {
                var query = new EventLogQuery(log, PathType.LogName,
                    $"*[System[(Level=1 or Level=2) and TimeCreated[@SystemTime>='{since.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffZ}']]]")
                    { ReverseDirection = true };
                using var reader = new EventLogReader(query);
                for (var i = 0; i < MaxPerLog; i++)
                {
                    using var record = reader.ReadEvent();
                    if (record is null) break;
                    string message;
                    try { message = record.FormatDescription() ?? Raw(record, "no message template available"); }
                    catch (EventLogException) { message = Raw(record, "message could not be formatted"); }
                    events.Add(new DeviceEventDto($"{log}:{record.RecordId}:{record.TimeCreated?.ToUniversalTime().Ticks}",
                        $"{log}: {record.ProviderName}", record.Level == 1 ? "Critical" : "Error", message,
                        record.TimeCreated is { } created ? new DateTimeOffset(created.ToUniversalTime(), TimeSpan.Zero) : now, record.Id));
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or EventLogException or COMException)
            {
                result.Missing("system.events", ex is UnauthorizedAccessException ? CollectorState.PermissionDenied : CollectorState.Error,
                    $"{log} log: {ex.Message}", log);
            }
        }
        _since = now;
        result.Inventory = new InventoryDto { Events = events.Count > 0 ? events : null };
        return Task.FromResult(result);
    }
}
