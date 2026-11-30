using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NexusWatch.Launcher;

/// <summary>A program run on the launcher's behalf, with its output written to a log file.</summary>
internal sealed class ChildProcess : IDisposable
{
    private const int TerminateSignal = 15;

    private readonly Process _process;
    private readonly StreamWriter _log;
    private readonly Lock _writing = new();

    private ChildProcess(Process process, StreamWriter log) => (_process, _log) = (process, log);

    public int Id => _process.Id;
    public Task Exited => _process.WaitForExitAsync();
    public bool HasExited => _process.HasExited;
    public int ExitCode => _process.ExitCode;

    /// <summary>The previous run's log is kept beside the new one. The environment replaces the inherited one.</summary>
    public static ChildProcess Start(string executable, string workingDirectory, IReadOnlyDictionary<string, string> environment,
        string logPath, Action<string>? onLine = null, params string[] arguments)
    {
        if (File.Exists(logPath)) File.Move(logPath, logPath + ".previous", overwrite: true);
        var log = new StreamWriter(new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.Read)) { AutoFlush = true };

        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        start.Environment.Clear();
        foreach (var (key, value) in environment) start.Environment[key] = value;

        var child = new ChildProcess(new Process { StartInfo = start }, log);
        void Write(string? line)
        {
            if (line is null) return;
            lock (child._writing) { if (log.BaseStream is not null) log.WriteLine(line); }
            onLine?.Invoke(line);
        }
        child._process.OutputDataReceived += (_, e) => Write(e.Data);
        child._process.ErrorDataReceived += (_, e) => Write(e.Data);
        try { child._process.Start(); }
        catch
        {
            child.Dispose();
            throw;
        }
        child._process.StandardInput.Close();
        child._process.BeginOutputReadLine();
        child._process.BeginErrorReadLine();
        return child;
    }

    /// <summary>
    /// Asks for a graceful stop where the system allows it. Windows has no equivalent for a child without its own
    /// console, so the process is ended; neither the server nor the agent can be corrupted by that.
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

    /// <summary>Ends a process left behind by a launcher that was killed. Only a process running our own file.</summary>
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
