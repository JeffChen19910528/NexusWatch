using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NexusWatch.Launcher;

/// <summary>The monitoring server as a child process, with its output written to a log file.</summary>
internal sealed class ServerProcess : IDisposable
{
    /// <summary>The server's log message after creating the first administrator.</summary>
    internal const string AdministratorCreatedMessage = "First administrator created";
    private const int TerminateSignal = 15;

    private readonly Process _process;
    private readonly StreamWriter _log;
    private readonly Lock _writing = new();

    private ServerProcess(Process process, StreamWriter log) => (_process, _log) = (process, log);

    public int Id => _process.Id;
    public Task Exited => _process.WaitForExitAsync();
    public int ExitCode => _process.ExitCode;

    public static ServerProcess Start(ProgramFiles files, IReadOnlyDictionary<string, string> environment, string logPath,
        Action onAdministratorCreated)
    {
        if (File.Exists(logPath)) File.Move(logPath, logPath + ".previous", overwrite: true);
        var log = new StreamWriter(new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.Read)) { AutoFlush = true };

        var start = new ProcessStartInfo(files.ServerExecutable)
        {
            // The content root, which holds appsettings.json and the web interface.
            WorkingDirectory = files.ServerDirectory,
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        start.Environment.Clear();
        foreach (var (key, value) in environment) start.Environment[key] = value;

        var server = new ServerProcess(new Process { StartInfo = start }, log);
        void Write(string? line)
        {
            if (line is null) return;
            lock (server._writing) { if (log.BaseStream is not null) log.WriteLine(line); }
            if (line.Contains(AdministratorCreatedMessage, StringComparison.Ordinal)) onAdministratorCreated();
        }
        server._process.OutputDataReceived += (_, e) => Write(e.Data);
        server._process.ErrorDataReceived += (_, e) => Write(e.Data);
        server._process.Start();
        server._process.StandardInput.Close();
        server._process.BeginOutputReadLine();
        server._process.BeginErrorReadLine();
        return server;
    }

    /// <summary>Waits until the server reports that it, its database and its workers are healthy.</summary>
    public async Task WaitUntilReadyAsync(string url, TimeSpan timeout, CancellationToken ct)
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
            if (_process.HasExited) throw new LauncherException(Text.Pick("The server stopped during startup.", "伺服器在啟動過程中停止了。"));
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

    /// <summary>
    /// Asks for a graceful stop where the system allows it. Windows has no equivalent for a child without its own
    /// console, so the process is ended; the server keeps no state outside database transactions.
    /// </summary>
    public async Task StopAsync(TimeSpan grace)
    {
        if (!_process.HasExited && !OperatingSystem.IsWindows())
        {
            _ = Signal(_process.Id, TerminateSignal);
            await Task.WhenAny(Exited, Task.Delay(grace));
        }
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            await Task.WhenAny(Exited, Task.Delay(TimeSpan.FromSeconds(10)));
        }
    }

    /// <summary>Ends a server left behind by a launcher that was killed. Only a process running our own file.</summary>
    public static bool KillLeftover(int processId, string appDirectory)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            var path = process.MainModule?.FileName;
            if (path is null || !IsInside(path, appDirectory)) return false;
            process.Kill(entireProcessTree: true);
            process.WaitForExit(TimeSpan.FromSeconds(10));
            return true;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    internal static bool IsInside(string path, string directory) =>
        Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    public void Dispose()
    {
        _process.Dispose();
        lock (_writing) _log.Dispose();
    }

    [DllImport("libc", EntryPoint = "kill")]
    private static extern int Signal(int processId, int signal);
}
