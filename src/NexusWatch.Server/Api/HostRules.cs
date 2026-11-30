namespace NexusWatch.Server.Api;

/// <summary>Accepts exactly one host name or address, so a check can never be turned into a scan.</summary>
public static class HostRules
{
    public static bool IsSingleHost(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var kind = Uri.CheckHostName(value);
        if (kind is UriHostNameType.IPv4 or UriHostNameType.IPv6) return true;
        // A real DNS name never ends in a purely numeric label; "10.0.0.1-254" is an address range.
        return kind == UriHostNameType.Dns && !value.TrimEnd('.').Split('.')[^1].All(c => char.IsAsciiDigit(c) || c == '-');
    }
}
