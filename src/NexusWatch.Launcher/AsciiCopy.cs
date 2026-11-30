using System.Text;

namespace NexusWatch.Launcher;

/// <summary>
/// A temporary copy of initdb's input files under an English-only path. initdb writes that path into SQL which is
/// read as UTF-8, while Windows passes it in the system code page, so a Chinese user name made initialisation fail.
/// Only data files are copied (no programs or libraries), and the copy is removed afterwards.
/// </summary>
internal sealed class AsciiCopy : IDisposable
{
    private AsciiCopy(string directory) => Directory = directory;

    public string Directory { get; }

    /// <summary>Folders that normally have English names whatever the user is called.</summary>
    public static IEnumerable<string> WindowsCandidates() =>
    [
        Path.GetTempPath(),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Environment.GetEnvironmentVariable("PUBLIC") ?? "",
    ];

    /// <returns>Null when the original path can be used as it is.</returns>
    public static AsciiCopy? IfNeeded(string source, IEnumerable<string> candidates)
    {
        if (Ascii.IsValid(source)) return null;
        foreach (var parent in candidates.Where(c => c.Length > 0 && Ascii.IsValid(c)))
        {
            // A new random name: nobody can have prepared the folder in advance.
            var target = Path.Combine(parent, "NexusWatch-initdb-" + Guid.NewGuid().ToString("N"));
            try
            {
                Copy(source, target);
                return new(target);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Delete(target);
            }
        }
        throw new LauncherException(Text.Pick(
            "No writable folder with an English-only path was found. Use --data-dir with such a path.",
            "找不到可寫入且路徑只含英數字的資料夾。請用 --data-dir 指定這樣的位置。"));
    }

    private static void Copy(string source, string target)
    {
        System.IO.Directory.CreateDirectory(target);
        foreach (var file in System.IO.Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        foreach (var child in System.IO.Directory.GetDirectories(source))
            Copy(child, Path.Combine(target, Path.GetFileName(child)));
    }

    private static void Delete(string directory)
    {
        try { if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* harmless data files */ }
    }

    public void Dispose() => Delete(Directory);
}
