using System.ComponentModel;

namespace NexusWatch.Launcher;

/// <summary>
/// The bundled agent, which monitors the computer the program runs on. It is optional: every failure here is
/// reported and the server keeps running. It talks to the server like any other agent.
/// </summary>
internal sealed class LocalAgent : IDisposable
{
    /// <summary>The server command that writes an enrollment token for this computer.</summary>
    internal const string TokenCommand = "local-agent-token";
    internal const int AgentExistsExitCode = 3;
    /// <summary>The agent's log messages the launcher reports to the person watching the window.</summary>
    internal const string RegisteredMessage = "Registered as agent";
    internal const string RejectedMessage = "rejected this agent's credential";
    internal const string RegistrationFailedMessage = "Registration failed";

    /// <summary>Server settings, several of them secrets, that the agent has no use for.</summary>
    private static readonly string[] ServerOnly =
        ["ConnectionStrings__", "Bootstrap__", "Smtp__", "Security__", "DataProtection__", "ASPNETCORE_", "NEXUSWATCH_ADMIN_"];

    private readonly ChildProcess _process;
    private bool _exitReported;

    private LocalAgent(ChildProcess process) => _process = process;

    public int Id => _process.Id;

    /// <returns>The running agent, or null when this computer is not monitored by it; the reason has been printed.</returns>
    public static async Task<LocalAgent?> StartAsync(ProgramFiles files, DataLayout layout,
        IReadOnlyDictionary<string, string> serverEnvironment, string serverUrls, CancellationToken ct)
    {
        if (files.AgentExecutable is not { } executable)
        {
            Say("There is no agent for this system, so this computer is not monitored.", "此系統沒有 Agent，不會監控這台電腦。");
            return null;
        }
        try
        {
            Directory.CreateDirectory(layout.Agent);
            if (!File.Exists(layout.AgentIdentity) && !await RequestTokenAsync(files, layout, serverEnvironment, ct)) return null;

            var environment = BuildEnvironment(serverEnvironment, layout, ServerAddress(serverUrls));
            var failureReported = false;
            var rejectionReported = false;
            var process = ChildProcess.Start(executable, files.AgentDirectory, environment, layout.AgentLog, line =>
            {
                if (line.Contains(RegisteredMessage, StringComparison.Ordinal))
                    Say("This computer is registered. Its data appears in about a minute.", "這台電腦已註冊成功，約一分鐘後會出現資料。");
                else if (!failureReported && line.Contains(RegistrationFailedMessage, StringComparison.Ordinal))
                {
                    failureReported = true;
                    Say($"The local agent could not register yet and keeps trying. See {layout.AgentLog}",
                        $"本機 Agent 尚未註冊成功，會持續重試。請查看 {layout.AgentLog}");
                }
                else if (!rejectionReported && line.Contains(RejectedMessage, StringComparison.Ordinal))
                {
                    rejectionReported = true;
                    Say($"The server refuses the local agent (was it revoked?). To enroll it again, stop NexusWatch and delete {layout.Agent}",
                        $"伺服器拒絕本機 Agent（是否已撤銷？）。若要重新註冊，請停止 NexusWatch 後刪除 {layout.Agent}");
                }
            });
            Say("Local agent started for this computer.", "已啟動監控這台電腦的本機 Agent。");
            return new LocalAgent(process);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Say($"The local agent could not be started: {e.Message}", $"無法啟動本機 Agent：{e.Message}");
            return null;
        }
    }

    private static async Task<bool> RequestTokenAsync(ProgramFiles files, DataLayout layout,
        IReadOnlyDictionary<string, string> serverEnvironment, CancellationToken ct)
    {
        var environment = new Dictionary<string, string>(serverEnvironment);
        environment.Remove("Bootstrap__AdminEmail");
        environment.Remove("Bootstrap__AdminPassword");
        File.Delete(layout.AgentTokenFile);

        using var command = ChildProcess.Start(files.ServerExecutable, files.ServerDirectory, environment, layout.AgentSetupLog,
            null, TokenCommand, layout.AgentTokenFile);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        try { await command.Exited.WaitAsync(limit.Token); }
        catch (OperationCanceledException)
        {
            await command.StopAsync(TimeSpan.FromSeconds(2));
            ct.ThrowIfCancellationRequested();
        }

        if (command.HasExited && command.ExitCode == 0 && File.Exists(layout.AgentTokenFile)) return true;
        if (command.HasExited && command.ExitCode == AgentExistsExitCode)
            Say("""
                This computer already has an agent that was set up separately, so the built-in one was not started.
                To let this program do the monitoring: stop that agent, revoke it in "Agent Management", then restart NexusWatch.
                """, """
                這台電腦已經有另外設定的 Agent，因此沒有啟動內建的 Agent。
                若要改由本程式監控：停止原本的 Agent，在「Agent 管理」撤銷它，再重新啟動 NexusWatch。
                """);
        else
            Say($"The local agent could not be enrolled. See {layout.AgentSetupLog}",
                $"本機 Agent 註冊失敗，請查看 {layout.AgentSetupLog}");
        return false;
    }

    /// <summary>
    /// The agent gets the same variables the user gave the program (so Agent__ settings in server.env apply to it),
    /// without the server's own settings.
    /// </summary>
    internal static Dictionary<string, string> BuildEnvironment(IReadOnlyDictionary<string, string> serverEnvironment,
        DataLayout layout, string serverAddress)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var result = new Dictionary<string, string>(comparer);
        foreach (var (key, value) in serverEnvironment)
            if (!ServerOnly.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                result[key] = value;
        void Default(string key, string value)
        {
            if (!result.TryGetValue(key, out var set) || set.Length == 0) result[key] = value;
        }

        Default("Agent__ServerUrl", serverAddress);
        // Keeps the agent away from the configuration of an agent installed on this computer as a service.
        Default("NEXUSWATCH_AGENT_CONFIG", Path.Combine(layout.Agent, "appsettings.json"));
        // Not overridable: the launcher looks here to decide whether to enroll.
        result["Agent__StateDirectory"] = layout.Agent;
        result["Agent__EnrollmentTokenFile"] = layout.AgentTokenFile;
        result.Remove("Agent__EnrollmentToken");
        return result;
    }

    /// <summary>Plain HTTP on this computer when the server offers it; otherwise the address the browser uses.</summary>
    internal static string ServerAddress(string urls)
    {
        var loopback = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(ServerConfiguration.IsLoopbackHttpOnly);
        return ServerConfiguration.BrowseUrl(loopback ?? urls);
    }

    /// <summary>Reports once that the agent has ended on its own. The server is unaffected.</summary>
    public void CheckStillRunning(DataLayout layout)
    {
        if (_exitReported || !_process.HasExited) return;
        _exitReported = true;
        Say($"The local agent stopped (exit {_process.ExitCode}); it no longer monitors this computer. See {layout.AgentLog}",
            $"本機 Agent 已停止（結束碼 {_process.ExitCode}），目前沒有監控這台電腦。請查看 {layout.AgentLog}");
    }

    public Task StopAsync() => _process.StopAsync(TimeSpan.FromSeconds(10));

    public void Dispose() => _process.Dispose();

    private static void Say(string english, string chinese) => Console.WriteLine(Text.Pick(english, chinese));
}
