using NexusWatch.Contracts;
using NexusWatch.Core;

namespace NexusWatch.Server.Services;

/// <summary>
/// How the series that the server both reads and retires are identified. Writers and readers must agree on
/// these, so they are defined only here. Agents send "service" and the hypervisor adapters send "hypervisor".
/// </summary>
public static class SeriesKeys
{
    public static (string, string)[] ProbeDimensions(MonitoredProbe probe) => [("probe", probe.Name), ("type", probe.Type.ToString())];

    /// <summary>The exact key of a check's samples.</summary>
    public static string Probe(MonitoredProbe probe) =>
        DimensionKey.Create(ProbeDimensions(probe).ToDictionary(d => d.Item1, d => d.Item2));

    /// <summary>Matches every sample of a check, whatever its type was.</summary>
    public static string ProbeByName(string name) => Single("probe", name);

    public static string Service(string name) => Single("service", name);

    public static string Hypervisor(string name) => Single("hypervisor", name);

    private static string Single(string dimension, string value) =>
        DimensionKey.Create(new Dictionary<string, string> { [dimension] = value });
}
