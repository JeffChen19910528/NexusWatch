using NexusWatch.Core;

namespace NexusWatch.Server.Data;

public static class DeviceQueries
{
    /// <summary>The scope filter shared by the device list, the overview and the topology.</summary>
    public static IQueryable<MonitoredDevice> Filter(this IQueryable<MonitoredDevice> query, string? environment, Guid? groupId, Guid? deviceId)
    {
        if (!string.IsNullOrEmpty(environment)) query = query.Where(d => d.Environment == environment);
        if (groupId is not null) query = query.Where(d => d.GroupId == groupId);
        if (deviceId is not null) query = query.Where(d => d.Id == deviceId);
        return query;
    }
}
