using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NexusWatch.Launcher;

/// <summary>Everything the program writes lives under one folder, so backup and removal are one operation.</summary>
internal sealed record DataLayout(string Root)
{
    /// <summary>Extracted program files. Safe to delete while stopped; recreated on the next start.</summary>
    public string App => Path.Combine(Root, "app");
    public string Database => Path.Combine(Root, "db");
    /// <summary>Keys that decrypt stored third-party secrets. Back up together with the database.</summary>
    public string Keys => Path.Combine(Root, "keys");
    public string Logs => Path.Combine(Root, "logs");
    public string ServerLog => Path.Combine(Logs, "server.log");
    public string DatabaseLog => Path.Combine(Logs, "postgres.log");
    public string Settings => Path.Combine(Root, "settings.json");
    /// <summary>Optional KEY=VALUE lines passed to the server, for HTTPS, SMTP or an external database.</summary>
    public string ServerEnvironmentFile => Path.Combine(Root, "server.env");
    public string Lock => Path.Combine(Root, "launcher.lock");
    public string RunState => Path.Combine(Root, "run.json");
    public string StopRequest => Path.Combine(Root, "stop.request");

    public void Create()
    {
        foreach (var directory in new[] { Root, App, Keys, Logs }) Directory.CreateDirectory(directory);
        // The folder holds the database password and encryption keys. On Windows the profile ACL already limits access.
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}

internal sealed class LauncherSettings
{
    public int ServerPort { get; set; } = 5180;
    public int DatabasePort { get; set; } = 55433;
    /// <summary>Password of the bundled database, which listens on loopback only.</summary>
    public string DatabasePassword { get; set; } = "";
    /// <summary>Set once the server reports that an administrator exists, so the question is not asked again.</summary>
    public bool AdministratorCreated { get; set; }

    public static LauncherSettings Load(string path)
    {
        if (!File.Exists(path)) return new() { DatabasePassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)) };
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), LauncherJson.Default.LauncherSettings)
                   ?? throw new JsonException("empty");
        }
        catch (JsonException)
        {
            // Replacing it would generate a new password and lock the program out of the existing database.
            throw new LauncherException(Text.Pick($"{path} is damaged. Restore it from a backup.", $"{path} 已損毀，請從備份還原。"));
        }
    }

    public void Save(string path) => AtomicFile.Write(path, JsonSerializer.Serialize(this, LauncherJson.Default.LauncherSettings));
}

/// <summary>Written while running so that other invocations can find the instance and a crash can be cleaned up.</summary>
internal sealed record RunState(string? Url, int? ServerProcessId)
{
    public static RunState? Read(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), LauncherJson.Default.RunState) : null; }
        catch (Exception e) when (e is JsonException or IOException) { return null; }
    }

    public void Write(string path) => AtomicFile.Write(path, JsonSerializer.Serialize(this, LauncherJson.Default.RunState));
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(LauncherSettings))]
[JsonSerializable(typeof(RunState))]
internal sealed partial class LauncherJson : JsonSerializerContext;

internal static class AtomicFile
{
    public static void Write(string path, string content)
    {
        var temporary = path + ".tmp";
        File.Delete(temporary);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var writer = new StreamWriter(new FileStream(temporary, options))) writer.Write(content);
        File.Move(temporary, path, overwrite: true);
    }
}
