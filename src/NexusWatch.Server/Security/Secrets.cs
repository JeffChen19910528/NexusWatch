using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;

namespace NexusWatch.Server.Security;

public static class Secrets
{
    /// <summary>256-bit random secret, URL safe.</summary>
    public static string Generate() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>A plain SHA-256 is sufficient because only high-entropy generated secrets are hashed this way.</summary>
    public static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}

/// <summary>Encrypts third-party credentials (SNMP, vSphere, webhook) at rest.</summary>
public sealed class SecretProtector(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector("NexusWatch.StoredCredentials.v1");

    /// <summary>Null or empty input keeps <paramref name="existing"/>, so clients never need to resend secrets.</summary>
    public string? Protect(string? plaintext, string? existing = null) =>
        string.IsNullOrEmpty(plaintext) ? existing : _protector.Protect(plaintext);

    public string? Unprotect(string? value) => value is null ? null : _protector.Unprotect(value);
}

public static partial class Redactor
{
    [GeneratedRegex("""(?i)\b(password|passwd|pwd|secret|token|community|api[_-]?key|authorization)\b(\s*[=:]\s*|\s+)("[^"]*"|'[^']*'|[^\s;,&]+)""")]
    private static partial Regex SecretPattern();

    [GeneratedRegex(@"(?i)(https?://)[^/\s:@]+:[^/\s@]+@")]
    private static partial Regex UrlCredentials();

    /// <summary>Applied to free text that originates outside the server (event messages, diagnostics).</summary>
    public static string Redact(string text) =>
        UrlCredentials().Replace(SecretPattern().Replace(text, "$1$2[REDACTED]"), "$1[REDACTED]@");
}
