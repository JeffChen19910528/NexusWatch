using System.Text;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Hosting;

/// <summary>
/// Command line: "local-agent-token &lt;file&gt;" writes a one-time enrollment token for the agent on this computer.
/// Like "create-admin", it needs the server's own configuration and database access; there is no network equivalent.
/// The token goes to a file only the current user can read, never to the console or the log.
/// </summary>
public static class LocalAgentCommand
{
    public const string Name = "local-agent-token";
    public const int Issued = 0;
    public const int Failed = 1;
    public const int AgentExists = 3;

    /// <returns>True when the command was given, so the server should exit instead of serving requests.</returns>
    public static async Task<bool> RunLocalAgentCommandAsync(this WebApplication app, string[] args)
    {
        var index = Array.IndexOf(args, Name);
        if (index < 0) return false;

        var path = args.ElementAtOrDefault(index + 1);
        var platform = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : null;
        if (string.IsNullOrWhiteSpace(path) || platform is null)
        {
            app.Logger.LogError("Usage: {Command} <file>. Only Windows and Linux have an agent.", Name);
            Environment.ExitCode = Failed;
            return true;
        }

        // The database is expected to be migrated already: the launcher calls this once the server is ready.
        await using var scope = app.Services.CreateAsyncScope();
        var (token, error) = await scope.ServiceProvider.GetRequiredService<AgentEnrollmentService>()
            .CreateLocalTokenAsync(Environment.MachineName, platform, CancellationToken.None);
        if (token is null)
        {
            app.Logger.LogWarning("No local enrollment token was issued: {Reason}", error!.Message);
            Environment.ExitCode = error.Kind == ErrorKind.Conflict ? AgentExists : Failed;
            return true;
        }

        WritePrivately(path, token.Token);
        Environment.ExitCode = Issued;
        return true;
    }

    private static void WritePrivately(string path, string content)
    {
        File.Delete(path);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        // On Windows the folder's permissions apply; the launcher keeps it inside the user's profile by default.
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var writer = new StreamWriter(new FileStream(path, options), new UTF8Encoding(false));
        writer.Write(content);
    }
}
