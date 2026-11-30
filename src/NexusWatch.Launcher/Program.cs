using System.Runtime.InteropServices;
using NexusWatch.Launcher;

try { Console.OutputEncoding = new System.Text.UTF8Encoding(false); }
catch (IOException) { /* no console */ }

using var stopping = new CancellationTokenSource();
using var finished = new ManualResetEventSlim();

void RequestStop(PosixSignalContext context)
{
    context.Cancel = true;
    try { stopping.Cancel(); }
    catch (ObjectDisposedException) { return; }
    // Closing the console window (SIGHUP on Windows) ends the process as soon as this handler returns,
    // so wait here for the database to be stopped. Windows allows about five seconds.
    if (OperatingSystem.IsWindows() && context.Signal != PosixSignal.SIGINT) finished.Wait(TimeSpan.FromSeconds(4.8));
}

using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, RequestStop);
using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, RequestStop);
using var hangUp = PosixSignalRegistration.Create(PosixSignal.SIGHUP, RequestStop);

var command = Command.Start;
try
{
    var arguments = LauncherArguments.Parse(args, Environment.GetEnvironmentVariable);
    command = arguments.Command;
    if (command == Command.Help)
    {
        Console.WriteLine(LauncherArguments.Usage);
        return 0;
    }
    if (!OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess)
        throw new LauncherException(Text.Pick("Do not run NexusWatch as root: the database refuses to start. Use a normal user.",
            "請不要用 root 執行 NexusWatch（資料庫會拒絕啟動），請改用一般使用者。"));
    // Without OpenSSL the runtime aborts at the first cryptographic call, with no hint of what to install.
    if (command == Command.Start && OperatingSystem.IsLinux()
        && !new[] { "libssl.so.3", "libssl.so.1.1" }.Any(name => NativeLibrary.TryLoad(name, out _)))
        throw new LauncherException(Text.Pick(
            "OpenSSL is missing. Install it first, for example: sudo apt install libssl3 (or: sudo dnf install openssl-libs)",
            "缺少 OpenSSL，請先安裝，例如：sudo apt install libssl3（或：sudo dnf install openssl-libs）"));

    var instance = new StandaloneInstance(arguments);
    return command switch
    {
        Command.Stop => await instance.StopAsync(stopping.Token),
        Command.Status => instance.Status(),
        _ => await instance.StartAsync(stopping.Token),
    };
}
catch (OperationCanceledException) when (stopping.IsCancellationRequested)
{
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine();
    Console.Error.WriteLine(e is LauncherException ? e.Message : e.ToString());
    // A double-clicked window would otherwise close before the message can be read.
    if (command == Command.Start && !Console.IsInputRedirected && !stopping.IsCancellationRequested)
    {
        Console.Error.WriteLine(Text.Pick("Press Enter to close.", "按 Enter 關閉視窗。"));
        Console.ReadLine();
    }
    return 1;
}
finally
{
    finished.Set();
}
