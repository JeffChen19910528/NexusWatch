using NexusWatch.Contracts;

namespace NexusWatch.Server.Services;

/// <summary>
/// The contracts declare members as non-null, but JSON from a faulty or hostile agent need not respect that.
/// Unusable entries are dropped here, once, so that nothing behind this point has to guard against them.
/// A list that is absent stays absent: it means "not collected".
/// </summary>
public static class AgentPayload
{
    public static List<T>? Present<T>(IEnumerable<T?>? items, Func<T, bool>? usable = null) where T : class =>
        items?.Where(x => x is not null && (usable is null || usable(x))).Select(x => x!).ToList();

    public static InventoryDto Normalize(InventoryDto i) => i with
    {
        System = i.System is { } s ? s with { Hostname = s.Hostname ?? "", IpAddresses = Present(s.IpAddresses) ?? [] } : null,
        Disks = Present(i.Disks, d => d.Name is not null),
        NetworkInterfaces = Present(i.NetworkInterfaces, n => n.Name is not null)
            ?.Select(n => n with { Status = n.Status ?? "", IpAddresses = Present(n.IpAddresses) ?? [] }).ToList(),
        Processes = Present(i.Processes, p => p.Name is not null),
        Services = Present(i.Services, x => !string.IsNullOrEmpty(x.Name)),
        Iis = i.Iis is { } iis ? Normalize(iis) : null,
        Hypervisors = Present(i.Hypervisors, h => h.Provider is not null && h.Name is not null)
            ?.Select(h => h with
            {
                VirtualMachines = Present(h.VirtualMachines, v => v.ExternalId is not null)
                    ?.Select(v => v with { Unavailable = Present(v.Unavailable) ?? [] }).ToList() ?? [],
            }).ToList(),
        Events = Present(i.Events),
    };

    private static IisInventoryDto Normalize(IisInventoryDto iis) => iis with
    {
        ServerStatus = iis.ServerStatus ?? "Unknown",
        Sites = Present(iis.Sites, s => s.Name is not null)
            ?.Select(s => s with { Bindings = Present(s.Bindings) }).ToList() ?? [],
        ApplicationPools = Present(iis.ApplicationPools, p => p.Name is not null)
            ?.Select(p => p with { Workers = Present(p.Workers) ?? [] }).ToList() ?? [],
    };
}
