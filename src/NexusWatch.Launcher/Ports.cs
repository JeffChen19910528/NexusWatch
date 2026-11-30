using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NexusWatch.Launcher;

internal static class Ports
{
    public static bool IsFree(int port)
    {
        // A listener on another address (for example a container publishing the port) also counts as taken.
        if (IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port)) return false;
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
            listener.Start();
            return true;
        }
        catch (SocketException) { return false; }
    }

    public static int FindFree(int preferred, Func<int, bool> isFree, params int[] excluded)
    {
        for (var port = preferred; port < preferred + 200 && port <= 65535; port++)
            if (!excluded.Contains(port) && isFree(port)) return port;
        throw new LauncherException(Text.Pick($"No free port near {preferred}.", $"{preferred} 附近沒有可用的連接埠。"));
    }
}
