using System.Runtime.InteropServices;

namespace NexusWatch.Launcher;

/// <summary>Console messages in English or Traditional Chinese, following the operating system.</summary>
internal static class Text
{
    private const int ChinesePrimaryLanguage = 0x04;

    public static bool Chinese { get; set; } = Detect(Environment.GetEnvironmentVariable);

    public static string Pick(string english, string chinese) => Chinese ? chinese : english;

    internal static bool Detect(Func<string, string?> environment)
    {
        var chosen = environment("NEXUSWATCH_LANG");
        if (string.IsNullOrEmpty(chosen) && OperatingSystem.IsWindows())
            return (GetUserDefaultUILanguage() & 0x3ff) == ChinesePrimaryLanguage;
        chosen = new[] { chosen, environment("LC_ALL"), environment("LC_MESSAGES"), environment("LANG") }
            .FirstOrDefault(v => !string.IsNullOrEmpty(v));
        return chosen?.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ?? false;
    }

    [DllImport("kernel32.dll")]
    private static extern ushort GetUserDefaultUILanguage();
}

/// <summary>A failure with a message meant for the person running the program; no stack trace is shown.</summary>
internal sealed class LauncherException(string message) : Exception(message);
