namespace NexusWatch.Core;

/// <summary>Whether a device is online, from what has been observed about it. No storage and no clock of its own.</summary>
public static class DeviceStatusRules
{
    /// <summary>For a device with at least one active agent.</summary>
    /// <param name="warmingUp">The server started too recently to have heard from every agent.</param>
    /// <returns>Null when nothing may be concluded yet, so the current status has to be kept.</returns>
    public static DeviceStatus? FromHeartbeat(DateTimeOffset? lastHeartbeat, DateTimeOffset now, TimeSpan offlineAfter, bool warmingUp)
    {
        if (lastHeartbeat is null) return DeviceStatus.Unknown;
        if (now - lastHeartbeat <= offlineAfter) return DeviceStatus.Online;
        return warmingUp ? null : DeviceStatus.Offline;
    }

    /// <summary>For a device without an agent: online when any of the server's own checks reaches it.</summary>
    public static DeviceStatus FromChecks(IReadOnlyCollection<bool> results) =>
        results.Count == 0 ? DeviceStatus.Unknown : results.Contains(true) ? DeviceStatus.Online : DeviceStatus.Offline;
}
