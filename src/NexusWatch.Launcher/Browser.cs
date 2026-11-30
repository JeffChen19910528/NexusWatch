using System.Diagnostics;

namespace NexusWatch.Launcher;

internal static class Browser
{
    /// <summary>Best effort: a computer without a desktop still prints the address.</summary>
    public static void Open(string url)
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open")
            {
                ArgumentList = { url }, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Console.WriteLine(Text.Pick($"Open this address in a browser: {url}", $"請用瀏覽器開啟：{url}"));
        }
    }
}
