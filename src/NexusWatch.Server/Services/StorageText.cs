using System.Diagnostics.CodeAnalysis;

namespace NexusWatch.Server.Services;

/// <summary>Fits untrusted agent text into database columns.</summary>
public static class StorageText
{
    public static string Truncate(string? value, int max) => value is null ? "" : value.Length > max ? value[..max] : value;

    /// <summary>Truncates and removes NUL characters, which PostgreSQL cannot store. Null stays null.</summary>
    [return: NotNullIfNotNull(nameof(value))]
    public static string? Clean(string? value, int max) => value is null ? null : Truncate(value.Replace("\0", ""), max);
}
