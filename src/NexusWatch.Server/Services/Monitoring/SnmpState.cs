using System.Collections.Concurrent;
using NexusWatch.Monitoring;

namespace NexusWatch.Server.Services;

/// <summary>Remembers the previous SNMP reading per device, which rates are derived from.</summary>
public sealed class SnmpState
{
    private readonly ConcurrentDictionary<Guid, SnmpSnapshot> _previous = new();

    /// <summary>Stores the new reading and returns the one it replaces.</summary>
    public SnmpSnapshot? Exchange(Guid deviceId, SnmpSnapshot current)
    {
        _previous.TryGetValue(deviceId, out var previous);
        _previous[deviceId] = current;
        return previous;
    }

    /// <summary>Call after a failed poll or a configuration change, so no rate spans the interruption.</summary>
    public void Forget(Guid deviceId) => _previous.TryRemove(deviceId, out _);
}
