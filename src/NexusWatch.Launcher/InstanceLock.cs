namespace NexusWatch.Launcher;

/// <summary>One instance per data folder. The operating system releases the lock even if the process is killed.</summary>
internal static class InstanceLock
{
    /// <returns>The held lock, or null when another instance has it.</returns>
    public static FileStream? TryAcquire(string path)
    {
        try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
    }
}
