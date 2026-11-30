using System.Text;
using System.Text.Json;

namespace NexusWatch.Agent.Core;

public sealed record AgentIdentity(Guid AgentId, Guid DeviceId, string Secret);

/// <summary>Protects the agent secret at rest using the platform's facilities.</summary>
public interface ICredentialProtector
{
    byte[] Protect(byte[] data);
    byte[] Unprotect(byte[] data);
}

public interface ICredentialStore
{
    AgentIdentity? Load();
    void Save(AgentIdentity identity);
}

public sealed class FileCredentialStore(string directory, ICredentialProtector protector) : ICredentialStore
{
    private readonly string _path = Path.Combine(directory, "identity.dat");

    public AgentIdentity? Load()
    {
        if (!File.Exists(_path)) return null;
        var json = Encoding.UTF8.GetString(protector.Unprotect(File.ReadAllBytes(_path)));
        return JsonSerializer.Deserialize<AgentIdentity>(json);
    }

    public void Save(AgentIdentity identity)
    {
        Directory.CreateDirectory(directory);
        var data = protector.Protect(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(identity)));
        AtomicFile.Write(_path, data, restrictToOwner: true);
    }
}

public static class AtomicFile
{
    /// <summary>Write-then-rename, so a crash never leaves a truncated file.</summary>
    public static void Write(string path, byte[] data, bool restrictToOwner = false)
    {
        var temporary = path + ".tmp";
        if (File.Exists(temporary)) File.Delete(temporary);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (restrictToOwner && !OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(temporary, options))
        {
            stream.Write(data);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }
}
