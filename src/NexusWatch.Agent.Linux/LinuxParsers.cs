using System.Globalization;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Linux;

/// <summary>Pure parsers for kernel and systemd text formats.</summary>
public static class LinuxParsers
{
    public readonly record struct CpuTimes(ulong Busy, ulong Total);

    public static CpuTimes ParseCpuTimes(string procStat)
    {
        var line = procStat.Split('\n').First(l => l.StartsWith("cpu ", StringComparison.Ordinal));
        // user nice system idle iowait irq softirq steal (guest time is already included in user).
        var v = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(8)
            .Select(s => ulong.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        if (v.Length < 4) throw new FormatException("Unexpected /proc/stat format.");
        ulong total = 0;
        foreach (var x in v) total += x;
        var idle = v[3] + (v.Length > 4 ? v[4] : 0);
        return new CpuTimes(total - idle, total);
    }

    public static double? CpuPercent(CpuTimes before, CpuTimes after) =>
        after.Total > before.Total && after.Busy >= before.Busy
            ? Math.Clamp((after.Busy - before.Busy) * 100.0 / (after.Total - before.Total), 0, 100)
            : null;

    /// <returns>Values in bytes.</returns>
    public static Dictionary<string, long> ParseMemInfo(string content)
    {
        var result = new Dictionary<string, long>();
        foreach (var line in content.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split([':', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && long.TryParse(parts[1], CultureInfo.InvariantCulture, out var value))
                result[parts[0]] = parts.Length > 2 && parts[2] == "kB" ? value * 1024 : value;
        }
        return result;
    }

    public sealed record Mount(string Device, string MountPoint, string FileSystem);

    private static readonly HashSet<string> RealFileSystems =
        ["ext2", "ext3", "ext4", "xfs", "btrfs", "zfs", "f2fs", "vfat", "exfat", "ntfs", "ntfs3", "fuseblk", "nfs", "nfs4", "cifs"];

    /// <summary>Real storage only, one entry per device (bind mounts report the same capacity twice).</summary>
    public static List<Mount> ParseMounts(string content)
    {
        static string Unescape(string s) => s.Replace("\\040", " ").Replace("\\011", "\t").Replace("\\134", "\\");
        return content.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Split(' '))
            // An overlay root (containerised or image-based hosts) is still the file system that can fill up.
            .Where(p => p.Length >= 3 && (RealFileSystems.Contains(p[2]) || (p[1] == "/" && p[2] == "overlay")))
            .Select(p => new Mount(Unescape(p[0]), Unescape(p[1]), p[2]))
            .GroupBy(m => m.Device).Select(g => g.MinBy(m => m.MountPoint.Length)!)
            .OrderBy(m => m.MountPoint, StringComparer.Ordinal).ToList();
    }

    public sealed record DiskStats(long Reads, long SectorsRead, long ReadMs, long Writes, long SectorsWritten, long WriteMs);

    public static Dictionary<string, DiskStats> ParseDiskStats(string content)
    {
        var result = new Dictionary<string, DiskStats>();
        foreach (var line in content.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 11) continue;
            long N(int i) => long.Parse(p[i], CultureInfo.InvariantCulture);
            result[p[2]] = new DiskStats(N(3), N(5), N(6), N(7), N(9), N(10));
        }
        return result;
    }

    public sealed record Unit(string Name, string Load, string Active, string Sub, string Description);

    /// <summary>Parses "systemctl list-units --type=service --all --no-legend --plain".</summary>
    public static List<Unit> ParseUnits(string content) => content.Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(l => l.TrimStart(' ', '●', '*').Split(' ', 5, StringSplitOptions.RemoveEmptyEntries))
        .Where(p => p.Length >= 4 && p[0].EndsWith(".service", StringComparison.Ordinal))
        .Select(p => new Unit(p[0], p[1], p[2], p[3], p.Length > 4 ? p[4].Trim() : p[0]))
        .ToList();

    public static ServiceState ToState(Unit unit) => unit.Active switch
    {
        "failed" => ServiceState.Failed,
        "active" => ServiceState.Running,
        "inactive" => ServiceState.Stopped,
        _ => ServiceState.Other,
    };

    public static Dictionary<string, string> ParseUnitFiles(string content) => content.Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Where(p => p.Length >= 2).GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First()[1]);

    public static Dictionary<string, string> ParseOsRelease(string content) => content.Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(l => l.Split('=', 2)).Where(p => p.Length == 2)
        .ToDictionary(p => p[0], p => p[1].Trim().Trim('"'));
}
