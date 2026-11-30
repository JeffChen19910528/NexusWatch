using System.Collections;

namespace NexusWatch.Launcher;

/// <summary>The order of operations for start, stop and status. Each step is implemented elsewhere.</summary>
internal sealed class StandaloneInstance(LauncherArguments arguments)
{
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(180);
    private readonly DataLayout _layout = new(arguments.DataDirectory);

    public async Task<int> StartAsync(CancellationToken ct)
    {
        _layout.Create();
        using var held = InstanceLock.TryAcquire(_layout.Lock);
        if (held is null) return AlreadyRunning();

        var settings = LauncherSettings.Load(_layout.Settings);
        var files = Payload.Extract(_layout.App,
            extracting: () => Say("Unpacking program files (first start of this version)...", "解開程式檔案（此版本第一次啟動）..."));
        var configuration = ServerConfiguration.Load(_layout.ServerEnvironmentFile, ProcessEnvironment());
        var database = configuration.UsesExternalDatabase ? null : new BundledDatabase(files, _layout);

        File.Delete(_layout.StopRequest);
        await CleanUpAfterCrashAsync(database, ct);

        // With an external database the accounts are the operator's business, so nothing is asked.
        var administrator = Administrator.FromEnvironment(Environment.GetEnvironmentVariable);
        if (database is not null && !settings.AdministratorCreated) administrator ??= Administrator.Prompt();
        else if (settings.AdministratorCreated) administrator = null;

        var port = ChooseServerPort(settings, configuration);
        var databaseStarted = false;
        ChildProcess? server = null;
        LocalAgent? agent = null;
        try
        {
            string? connection = null;
            if (database is not null)
            {
                settings.DatabasePort = Ports.FindFree(settings.DatabasePort, Ports.IsFree, port);
                settings.Save(_layout.Settings);
                if (!File.Exists(Path.Combine(_layout.Database, "PG_VERSION"))) Say("Creating the database...", "建立資料庫...");
                await database.InitializeAsync(settings.DatabasePassword, ct);
                Say("Starting the database...", "啟動資料庫...");
                // Set first: if cancelled while waiting, the database may already be running and must be stopped.
                databaseStarted = true;
                await database.StartAsync(settings.DatabasePort, ct);
                connection = BundledDatabase.ConnectionString(settings.DatabasePort, settings.DatabasePassword);
            }
            settings.Save(_layout.Settings);

            var environment = configuration.Build(_layout, port, connection, administrator);
            var url = ServerConfiguration.BrowseUrl(environment["ASPNETCORE_URLS"]);
            var created = false;
            Say("Starting the server...", "啟動伺服器...");
            server = ServerProcess.Start(files, environment, _layout.ServerLog, () =>
            {
                created = true;
                settings.AdministratorCreated = true;
                settings.Save(_layout.Settings);
                // Printed immediately: a generated password must not be lost if a later step fails.
                if (administrator is not null) ShowAdministrator(administrator);
            });
            new RunState(null, server.Id).Write(_layout.RunState);

            try { await ServerProcess.WaitUntilReadyAsync(server, url, ReadyTimeout, ct); }
            catch (LauncherException e)
            {
                throw new LauncherException($"{e.Message}{Environment.NewLine}{ToolRunner.Tail(_layout.ServerLog)}{Environment.NewLine}" +
                                            Text.Pick($"Full log: {_layout.ServerLog}", $"完整記錄：{_layout.ServerLog}"));
            }

            new RunState(url, server.Id).Write(_layout.RunState);
            if (database is not null && !created && !settings.AdministratorCreated)
            {
                // The database already had accounts, so the answers just given were not used.
                Say("Accounts already exist; the existing administrator is unchanged.", "資料庫中已有帳號，原有的管理員沒有變更。");
                settings.AdministratorCreated = true;
                settings.Save(_layout.Settings);
            }
            if (arguments.RunAgent)
            {
                agent = await LocalAgent.StartAsync(files, _layout, environment, environment["ASPNETCORE_URLS"], ct);
                if (agent is not null) new RunState(url, server.Id, agent.Id).Write(_layout.RunState);
            }
            ShowRunning(url);
            if (arguments.OpenBrowser) Browser.Open(url);

            await WaitForStopAsync(server, agent, ct);
            return 0;
        }
        finally
        {
            if (server is not null || databaseStarted) Say("Stopping...", "正在停止...");
            // The agent first, so that it does not report to a server that is going away.
            if (agent is not null)
            {
                await agent.StopAsync();
                agent.Dispose();
            }
            if (server is not null)
            {
                await server.StopAsync(TimeSpan.FromSeconds(15));
                server.Dispose();
            }
            if (database is not null && databaseStarted && await database.IsRunningAsync(CancellationToken.None)
                && !await database.StopAsync())
                Say($"The database did not stop cleanly. See {_layout.DatabaseLog}", $"資料庫沒有正常停止，請查看 {_layout.DatabaseLog}");
            File.Delete(_layout.RunState);
            File.Delete(_layout.StopRequest);
            Say("Stopped.", "已停止。");
        }
    }

    public async Task<int> StopAsync(CancellationToken ct)
    {
        if (!Directory.Exists(_layout.Root)) return NotRunning();
        using (var held = InstanceLock.TryAcquire(_layout.Lock))
        {
            if (held is not null)
            {
                // Nothing is managing the folder, but a killed launcher may have left processes running.
                if (!Directory.Exists(_layout.App) || Directory.GetDirectories(_layout.App).Length == 0) return NotRunning();
                var files = Payload.Extract(_layout.App);
                var cleaned = await CleanUpAfterCrashAsync(new BundledDatabase(files, _layout), ct);
                return cleaned ? 0 : NotRunning();
            }
        }

        await File.WriteAllTextAsync(_layout.StopRequest, "stop", ct);
        Say("Stopping the running instance...", "正在停止執行中的實例...");
        for (var attempt = 0; attempt < 240; attempt++)
        {
            await Task.Delay(500, ct);
            using var released = InstanceLock.TryAcquire(_layout.Lock);
            if (released is null) continue;
            Say("Stopped.", "已停止。");
            return 0;
        }
        throw new LauncherException(Text.Pick("The instance did not stop within two minutes.", "實例在兩分鐘內沒有停止。"));
    }

    /// <summary>Exit code 0 when running, 3 when not.</summary>
    public int Status()
    {
        if (!Directory.Exists(_layout.Root)) return NotRunning();
        using var held = InstanceLock.TryAcquire(_layout.Lock);
        if (held is not null) return NotRunning();
        var url = RunState.Read(_layout.RunState)?.Url;
        if (url is null) Say("Starting or stopping.", "啟動中或停止中。");
        else Say($"Running: {url}", $"執行中：{url}");
        return 0;
    }

    private int NotRunning()
    {
        Say("Not running.", "目前沒有執行。");
        return arguments.Command == Command.Stop ? 0 : 3;
    }

    /// <summary>Starting twice is what a second double-click does: show the instance that is already there.</summary>
    private int AlreadyRunning()
    {
        var url = RunState.Read(_layout.RunState)?.Url;
        if (url is null)
        {
            Say("NexusWatch is already starting. Please wait.", "NexusWatch 正在啟動中，請稍候。");
            return 0;
        }
        Say($"NexusWatch is already running: {url}", $"NexusWatch 已在執行中：{url}");
        if (arguments.OpenBrowser) Browser.Open(url);
        return 0;
    }

    private async Task<bool> CleanUpAfterCrashAsync(BundledDatabase? database, CancellationToken ct)
    {
        var cleaned = false;
        var previous = RunState.Read(_layout.RunState);
        if (previous?.AgentProcessId is { } agentId && ChildProcess.KillLeftover(agentId, _layout.App))
        {
            Say("Ended a local agent left over from an earlier run.", "已結束上次遺留的本機 Agent 行程。");
            cleaned = true;
        }
        if (previous?.ServerProcessId is { } id && ChildProcess.KillLeftover(id, _layout.App))
        {
            Say("Ended a server left over from an earlier run.", "已結束上次遺留的伺服器行程。");
            cleaned = true;
        }
        if (database is not null && await database.IsRunningAsync(ct))
        {
            Say("Stopping a database left over from an earlier run.", "正在停止上次遺留的資料庫。");
            if (!await database.StopAsync())
                throw new LauncherException(Text.Pick("The leftover database could not be stopped.", "無法停止遺留的資料庫。"));
            cleaned = true;
        }
        File.Delete(_layout.RunState);
        return cleaned;
    }

    private int ChooseServerPort(LauncherSettings settings, ServerConfiguration configuration)
    {
        if (configuration.CustomUrls is not null) return settings.ServerPort;
        if (arguments.Port is { } requested)
        {
            if (!Ports.IsFree(requested))
                throw new LauncherException(Text.Pick($"Port {requested} is in use.", $"連接埠 {requested} 已被占用。"));
            return settings.ServerPort = requested;
        }
        var chosen = Ports.FindFree(settings.ServerPort, Ports.IsFree);
        // The remembered port stays: bookmarks and local agents point at it, and the conflict may be temporary.
        if (chosen != settings.ServerPort)
            Say($"Port {settings.ServerPort} is in use; using {chosen} this time.", $"連接埠 {settings.ServerPort} 已被占用，這次改用 {chosen}。");
        return chosen;
    }

    private async Task WaitForStopAsync(ChildProcess server, LocalAgent? agent, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (File.Exists(_layout.StopRequest)) return;
            await Task.WhenAny(server.Exited, Task.Delay(500, ct));
            if (!ct.IsCancellationRequested && !server.HasExited) agent?.CheckStillRunning(_layout);
            if (!server.Exited.IsCompleted || ct.IsCancellationRequested) continue;
            // Ctrl+C reaches the child as well, so give our own signal a moment before calling this a crash.
            await Task.Delay(750, CancellationToken.None);
            if (ct.IsCancellationRequested) return;
            throw new LauncherException(Text.Pick($"The server stopped unexpectedly (exit {server.ExitCode}).",
                    $"伺服器意外停止（結束碼 {server.ExitCode}）。") + Environment.NewLine + ToolRunner.Tail(_layout.ServerLog));
        }
    }

    private static Dictionary<string, string> ProcessEnvironment() =>
        Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? "");

    private static void ShowAdministrator(AdministratorCredentials administrator)
    {
        Console.WriteLine();
        Say($"Administrator created: {administrator.Email}", $"已建立系統管理員：{administrator.Email}");
        if (administrator.Generated)
        {
            Say($"Password: {administrator.Password}", $"密碼：{administrator.Password}");
            Say("Write it down now. It is not saved anywhere and will not be shown again.", "請立刻記下來。系統不會儲存，也不會再顯示。");
        }
        Console.WriteLine();
    }

    private void ShowRunning(string url)
    {
        Console.WriteLine();
        Say($"NexusWatch is running: {url}", $"NexusWatch 已啟動：{url}");
        Say($"Data folder: {_layout.Root}", $"資料位置：{_layout.Root}");
        Say("To stop, press Ctrl+C or run \"NexusWatch stop\". Monitoring stops when this program stops.",
            "要停止請按 Ctrl+C 或執行「NexusWatch stop」。程式停止後就不會繼續監控。");
    }

    private static void Say(string english, string chinese) => Console.WriteLine(Text.Pick(english, chinese));
}
