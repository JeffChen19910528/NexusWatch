namespace NexusWatch.Launcher;

internal enum Command { Start, Stop, Status, Help }

internal sealed record LauncherArguments(Command Command, string DataDirectory, int? Port, bool OpenBrowser, bool RunAgent)
{
    public static LauncherArguments Parse(string[] args, Func<string, string?> environment)
    {
        var command = Command.Start;
        var data = environment("NEXUSWATCH_HOME");
        int? port = null;
        var browser = true;
        var agent = true;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "start": command = Command.Start; break;
                case "stop": command = Command.Stop; break;
                case "status": command = Command.Status; break;
                case "help" or "--help" or "-h": command = Command.Help; break;
                case "--no-browser": browser = false; break;
                case "--no-agent": agent = false; break;
                case "--data-dir": data = Value(args, ref i); break;
                case "--port":
                    var text = Value(args, ref i);
                    if (!int.TryParse(text, out var number) || number is < 1 or > 65535)
                        throw new LauncherException(Text.Pick($"Invalid port: {text}", $"連接埠不正確：{text}"));
                    port = number;
                    break;
                default:
                    throw new LauncherException(Text.Pick($"Unknown argument: {args[i]} (see --help)", $"不認得的參數：{args[i]}（請看 --help）"));
            }
        }
        return new(command, Path.GetFullPath(string.IsNullOrWhiteSpace(data) ? DefaultDataDirectory() : data), port, browser, agent);
    }

    private static string Value(string[] args, ref int index) =>
        index + 1 < args.Length
            ? args[++index]
            : throw new LauncherException(Text.Pick($"{args[index]} needs a value.", $"{args[index]} 需要一個值。"));

    /// <summary>
    /// %LOCALAPPDATA%\NexusWatch\Standalone, ~/.local/share/NexusWatch/Standalone or the macOS Application Support
    /// folder. Separate from the Windows agent, which keeps its data under ProgramData.
    /// </summary>
    private static string DefaultDataDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "NexusWatch", "Standalone");

    public static string Usage => Text.Pick("""
        NexusWatch standalone: monitoring server, web interface, database and an agent for this computer.

          NexusWatch [start]      start and open the browser (default; keep the window open)
          NexusWatch stop         stop a running instance
          NexusWatch status       show whether it is running

          --data-dir <folder>     where data is kept (or NEXUSWATCH_HOME)
          --port <number>         web port (default 5180, or the next free one)
          --no-browser            do not open the browser
          --no-agent              do not monitor this computer (server only)
        """, """
        NexusWatch 單機版：監控伺服器、網頁介面、資料庫與本機 Agent 合為一個程式。

          NexusWatch [start]      啟動並開啟瀏覽器（預設；使用期間請保持視窗開啟）
          NexusWatch stop         停止執行中的實例
          NexusWatch status       顯示是否正在執行

          --data-dir <資料夾>     資料存放位置（或環境變數 NEXUSWATCH_HOME）
          --port <號碼>           網頁連接埠（預設 5180，被占用時往後找）
          --no-browser            不自動開啟瀏覽器
          --no-agent              不監控這台電腦（只當伺服器）
        """);
}
