using System.Diagnostics;

namespace NexusWatch.Launcher;

/// <summary>The monitoring server as a child process.</summary>
internal static class ServerProcess
{
    /// <summary>The server's log message after creating the first administrator.</summary>
    internal const string AdministratorCreatedMessage = "First administrator created";

    public static ChildProcess Start(ProgramFiles files, IReadOnlyDictionary<string, string> environment, string logPath,
        Action onAdministratorCreated) =>
        // The working directory is the content root, which holds appsettings.json and the web interface.
        ChildProcess.Start(files.ServerExecutable, files.ServerDirectory, environment, logPath, line =>
        {
            if (line.Contains(AdministratorCreatedMessage, StringComparison.Ordinal)) onAdministratorCreated();
        });

    /// <summary>Waits until the server reports that it, its database and its workers are healthy.</summary>
    public static async Task WaitUntilReadyAsync(ChildProcess server, string url, TimeSpan timeout, CancellationToken ct)
    {
        var uri = new Uri(url + "/health/ready");
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false };
        // Only a status code is read, from this computer's own server, whose certificate may not name "localhost".
        if (uri.IsLoopback) handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };

        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < timeout)
        {
            ct.ThrowIfCancellationRequested();
            if (server.HasExited) throw new LauncherException(Text.Pick("The server stopped during startup.", "伺服器在啟動過程中停止了。"));
            try
            {
                using var response = await client.GetAsync(uri, ct);
                if (response.IsSuccessStatusCode) return;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { ct.ThrowIfCancellationRequested(); }
            await Task.Delay(500, ct);
        }
        throw new LauncherException(Text.Pick($"The server was not ready after {timeout.TotalSeconds:0} seconds.",
            $"伺服器在 {timeout.TotalSeconds:0} 秒內沒有就緒。"));
    }
}
