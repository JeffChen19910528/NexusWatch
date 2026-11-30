namespace NexusWatch.Launcher;

/// <summary>The private PostgreSQL cluster. It listens on loopback only and requires a password.</summary>
internal sealed class BundledDatabase(ProgramFiles files, DataLayout layout)
{
    private const string User = "nexuswatch";
    private const string OwnSettings = "nexuswatch.conf";
    /// <summary>STATUS_DLL_NOT_FOUND: on Windows the database needs the Visual C++ runtime.</summary>
    private const int MissingLibrary = unchecked((int)0xC0000135);

    public static string ConnectionString(int port, string password) =>
        $"Host=127.0.0.1;Port={port};Database=nexuswatch;Username={User};Password={password}";

    public async Task InitializeAsync(string password, CancellationToken ct)
    {
        if (File.Exists(Path.Combine(layout.Database, "PG_VERSION"))) return;
        if (Directory.Exists(layout.Database) && Directory.EnumerateFileSystemEntries(layout.Database).Any())
            throw new LauncherException(Text.Pick(
                $"{layout.Database} is not empty and is not a database. Nothing was changed.",
                $"{layout.Database} 不是空的，也不是資料庫。程式沒有更動任何檔案。"));

        // Created under a temporary name: an interrupted initialisation must not look like a usable database.
        var partial = layout.Database + ".partial";
        if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
        var passwordFile = Path.Combine(layout.Root, "initdb.password");
        AtomicFile.Write(passwordFile, password);
        try
        {
            List<string> options =
                ["-D", partial, "-U", User, $"--pwfile={passwordFile}", "--auth=scram-sha-256", "--encoding=UTF8", "--locale=C"];
            // Needed for non-English paths such as a Chinese user name; see AsciiCopy. Other systems use UTF-8 paths.
            using var inputs = OperatingSystem.IsWindows()
                ? AsciiCopy.IfNeeded(files.PostgresShare, AsciiCopy.WindowsCandidates())
                : null;
            if (inputs is not null) options.AddRange(["-L", inputs.Directory]);
            var result = await ToolRunner.RunAsync(files.PostgresTool("initdb"), options, readOutput: true, ct);
            if (result.ExitCode != 0)
            {
                var detail = result.Output;
                if (OperatingSystem.IsWindows() && !System.Text.Ascii.IsValid(layout.Root))
                    detail += Environment.NewLine + Text.Pick(
                        "The data folder path has non-English characters. If the error persists, use --data-dir with an English-only path.",
                        "資料位置的路徑含有非英文字元。若問題持續，請用 --data-dir 指定只含英數字的路徑。");
                throw Failure(Text.Pick("Creating the database failed.", "建立資料庫失敗。"), result.ExitCode, detail);
            }
        }
        finally { File.Delete(passwordFile); }
        if (Directory.Exists(layout.Database)) Directory.Delete(layout.Database);
        Directory.Move(partial, layout.Database);
    }

    public async Task<bool> IsRunningAsync(CancellationToken ct) =>
        File.Exists(Path.Combine(layout.Database, "PG_VERSION"))
        && (await ToolRunner.RunAsync(files.PostgresTool("pg_ctl"), ["status", "-D", layout.Database], readOutput: true, ct)).ExitCode == 0;

    public async Task StartAsync(int port, CancellationToken ct)
    {
        Configure(port);
        File.Delete(layout.DatabaseLog);
        var result = await ToolRunner.RunAsync(files.PostgresTool("pg_ctl"),
            ["start", "-D", layout.Database, "-l", layout.DatabaseLog, "-w", "-t", "120", "-s"], readOutput: false, ct);
        if (result.ExitCode != 0)
            throw Failure(Text.Pick("The database did not start.", "資料庫無法啟動。"), result.ExitCode, ToolRunner.Tail(layout.DatabaseLog));
    }

    /// <summary>A fast shutdown: open connections are closed and data is flushed.</summary>
    public async Task<bool> StopAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(70));
        var result = await ToolRunner.RunAsync(files.PostgresTool("pg_ctl"),
            ["stop", "-D", layout.Database, "-m", "fast", "-w", "-t", "60", "-s"], readOutput: true, limit.Token);
        return result.ExitCode == 0;
    }

    /// <summary>Settings the program owns are kept in a separate file, rewritten each start.</summary>
    internal void Configure(int port)
    {
        var main = Path.Combine(layout.Database, "postgresql.conf");
        var include = $"include = '{OwnSettings}'";
        if (!File.ReadAllLines(main).Contains(include)) File.AppendAllText(main, $"{Environment.NewLine}{include}{Environment.NewLine}");
        File.WriteAllText(Path.Combine(layout.Database, OwnSettings),
            $"# Rewritten on every start.\nlisten_addresses = '127.0.0.1'\nport = {port}\nunix_socket_directories = ''\n");
    }

    private static LauncherException Failure(string summary, int exitCode, string detail)
    {
        if (OperatingSystem.IsWindows() && exitCode == MissingLibrary)
            detail = Text.Pick(
                "Install the Microsoft Visual C++ Redistributable (x64): https://aka.ms/vs/17/release/vc_redist.x64.exe",
                "請安裝 Microsoft Visual C++ 可轉散發套件 (x64)：https://aka.ms/vs/17/release/vc_redist.x64.exe");
        return new($"{summary} (exit {exitCode}){Environment.NewLine}{detail}");
    }
}
