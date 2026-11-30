using System.Diagnostics;

namespace NexusWatch.Launcher;

internal sealed record ToolResult(int ExitCode, string Output);

internal static class ToolRunner
{
    /// <param name="readOutput">
    /// Must be false for "pg_ctl start": the database it leaves running inherits the pipes, which then never close.
    /// </param>
    public static async Task<ToolResult> RunAsync(string executable, IEnumerable<string> arguments, bool readOutput, CancellationToken ct)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,        };
        // PostgreSQL localises its messages in the system code page, which would be garbled when read as UTF-8.
        start.Environment["LC_MESSAGES"] = "C";
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {executable}.");
        process.StandardInput.Close();
        var output = readOutput ? process.StandardOutput.ReadToEndAsync(ct) : Task.FromResult("");
        var error = readOutput ? process.StandardError.ReadToEndAsync(ct) : Task.FromResult("");
        try { await process.WaitForExitAsync(ct); }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        return new(process.ExitCode, (await output + await error).Trim());
    }

    public static string Tail(string path, int lines = 25)
    {
        try
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            var last = new Queue<string>();
            while (reader.ReadLine() is { } line)
            {
                last.Enqueue(line);
                if (last.Count > lines) last.Dequeue();
            }
            return string.Join(Environment.NewLine, last);
        }
        catch (IOException) { return ""; }
    }
}
