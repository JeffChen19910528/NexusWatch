using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;

namespace NexusWatch.Agent.Core;

public static class AgentInfo
{
    public static readonly string Version =
        typeof(AgentInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "1.0.0";

    public static List<string> IpAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .Where(a => !IPAddress.IsLoopback(a) && !(a.AddressFamily == AddressFamily.InterNetworkV6 && a.IsIPv6LinkLocal))
                .Select(a => a.ToString()).Distinct().Take(32).ToList();
        }
        catch (NetworkInformationException) { return []; }
    }
}

public interface IPlatformInfo
{
    /// <summary>"windows" or "linux".</summary>
    string Platform { get; }
}
