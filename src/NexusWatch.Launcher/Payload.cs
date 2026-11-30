using System.Formats.Tar;
using System.IO.Compression;
using System.Reflection;

namespace NexusWatch.Launcher;

internal sealed record ProgramFiles(string ServerDirectory, string PostgresBin, string AgentDirectory)
{
    /// <summary>Null when the package has no agent for this system (macOS).</summary>
    public string? AgentExecutable
    {
        get
        {
            var name = OperatingSystem.IsWindows() ? "NexusWatch.Agent.Windows" : "NexusWatch.Agent.Linux";
            var path = Path.Combine(AgentDirectory, Executable(name));
            return File.Exists(path) ? path : null;
        }
    }
    public string ServerExecutable => Path.Combine(ServerDirectory, Executable("NexusWatch.Server"));
    public string PostgresTool(string name) => Path.Combine(PostgresBin, Executable(name));
    /// <summary>initdb's input files; the folder differs between platforms.</summary>
    public string PostgresShare => Path.GetDirectoryName(
        Directory.EnumerateFiles(Path.GetDirectoryName(PostgresBin)!, "postgres.bki", SearchOption.AllDirectories).FirstOrDefault())
        ?? throw new InvalidDataException("The package has no postgres.bki.");
    private static string Executable(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;
}

/// <summary>Unpacks the embedded server, agent and database into a folder named after the payload's content hash.</summary>
internal static class Payload
{
    public static ProgramFiles Extract(string appDirectory, Func<string, Stream?>? open = null, Action? extracting = null)
    {
        open ??= name => Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        using var idStream = open("payload.id") ?? throw new LauncherException(Text.Pick(
            "This build contains no program files. Create the package with: dotnet run scripts/package.cs",
            "這個建置沒有包含程式檔案。請用 dotnet run scripts/package.cs 打包。"));
        var id = new StreamReader(idStream).ReadToEnd().Trim();
        if (id.Length == 0 || !id.All(char.IsAsciiLetterOrDigit)) throw new InvalidDataException("Bad payload id.");

        var target = Path.Combine(appDirectory, id);
        if (!Directory.Exists(target))
        {
            extracting?.Invoke();
            // Extract beside the final name and rename, so an interrupted extraction is never used.
            var partial = target + ".partial";
            if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
            using (var server = Required(open, "payload.server.zip"))
                ZipFile.ExtractToDirectory(server, Path.Combine(partial, "server"));
            using (var agent = open("payload.agent.zip"))
                if (agent is not null) ZipFile.ExtractToDirectory(agent, Path.Combine(partial, "agent"));
            var postgres = Directory.CreateDirectory(Path.Combine(partial, "pgsql")).FullName;
            using (var archive = Required(open, "payload.postgres.tar.gz"))
            using (var gzip = new GZipStream(archive, CompressionMode.Decompress))
                TarFile.ExtractToDirectory(gzip, postgres, overwriteFiles: false);
            Directory.Move(partial, target);
        }
        RemoveOtherVersions(appDirectory, target);

        var files = new ProgramFiles(Path.Combine(target, "server"), Path.Combine(target, "pgsql", "bin"),
            Path.Combine(target, "agent"));
        // Zip archives built on Windows carry no Unix permissions.
        if (!OperatingSystem.IsWindows())
            foreach (var executable in new[] { files.ServerExecutable, files.AgentExecutable })
                if (executable is not null && File.Exists(executable))
                    File.SetUnixFileMode(executable, File.GetUnixFileMode(executable) | UnixFileMode.UserExecute);
        return files;
    }

    private static Stream Required(Func<string, Stream?> open, string name) =>
        open(name) ?? throw new InvalidDataException($"The package is missing {name}.");

    private static void RemoveOtherVersions(string appDirectory, string current)
    {
        foreach (var directory in Directory.GetDirectories(appDirectory))
        {
            if (Path.GetFullPath(directory) == Path.GetFullPath(current)) continue;
            try { Directory.Delete(directory, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* removed on a later start */ }
        }
    }
}
