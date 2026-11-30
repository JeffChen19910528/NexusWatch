namespace NexusWatch.Launcher;

/// <summary>
/// The environment given to the server. Precedence: variables already set, then server.env, then these defaults.
/// </summary>
internal sealed class ServerConfiguration
{
    public const string ConnectionKey = "ConnectionStrings__Database";
    private const string UrlsKey = "ASPNETCORE_URLS";
    private readonly Dictionary<string, string> _user;

    private ServerConfiguration(Dictionary<string, string> user) => _user = user;

    public static ServerConfiguration Load(string environmentFile, IReadOnlyDictionary<string, string> processEnvironment)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var user = new Dictionary<string, string>(comparer);
        if (File.Exists(environmentFile))
            foreach (var (key, value) in Parse(File.ReadAllLines(environmentFile))) user[key] = value;
        foreach (var (key, value) in processEnvironment) user[key] = value;
        return new(user);
    }

    internal static IEnumerable<(string Key, string Value)> Parse(IEnumerable<string> lines)
    {
        foreach (var line in lines.Select(l => l.Trim()))
        {
            var equals = line.IndexOf('=');
            if (line.StartsWith('#') || equals <= 0) continue;
            var value = line[(equals + 1)..].Trim();
            if (value.Length >= 2 && value[0] == value[^1] && value[0] is '"' or '\'') value = value[1..^1];
            yield return (line[..equals].Trim(), value);
        }
    }

    private string? Get(string key) => _user.TryGetValue(key, out var value) && value.Length > 0 ? value : null;

    /// <summary>True when the user supplied a database; the bundled one is then not started.</summary>
    public bool UsesExternalDatabase => Get(ConnectionKey) is not null;

    /// <summary>The user's listening addresses, or null to use loopback on a port chosen by the launcher.</summary>
    public string? CustomUrls => Get(UrlsKey);

    public Dictionary<string, string> Build(DataLayout layout, int port, string? bundledConnection, AdministratorCredentials? administrator)
    {
        var result = new Dictionary<string, string>(_user, _user.Comparer);
        void Default(string key, string value) { if (Get(key) is null) result[key] = value; }

        Default("ASPNETCORE_ENVIRONMENT", "Production");
        Default("DataProtection__KeyDirectory", layout.Keys);
        Default(UrlsKey, $"http://127.0.0.1:{port}");
        // Plain HTTP is acceptable only when nothing outside this computer can connect. Otherwise the server's
        // own default (HTTPS required) stays in force.
        if (IsLoopbackHttpOnly(result[UrlsKey])) Default("Security__RequireHttps", "false");
        if (bundledConnection is not null) result[ConnectionKey] = bundledConnection;

        // These are the launcher's own inputs; the server receives only the Bootstrap settings, and only when needed.
        result.Remove("NEXUSWATCH_ADMIN_EMAIL");
        result.Remove("NEXUSWATCH_ADMIN_PASSWORD");
        if (administrator is not null)
        {
            result["Bootstrap__AdminEmail"] = administrator.Email;
            result["Bootstrap__AdminPassword"] = administrator.Password;
        }
        return result;
    }

    internal static bool IsLoopbackHttpOnly(string urls)
    {
        var all = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return all.Length > 0 && all.All(u =>
            Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);
    }

    /// <summary>The address to open and to check health on. A wildcard binding is reached through localhost.</summary>
    internal static string BrowseUrl(string urls)
    {
        var first = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        foreach (var wildcard in new[] { "://+", "://*", "://0.0.0.0", "://[::]" })
            first = first.Replace(wildcard, "://localhost");
        return Uri.TryCreate(first, UriKind.Absolute, out var uri)
            ? uri.GetLeftPart(UriPartial.Authority)
            : throw new LauncherException(Text.Pick($"ASPNETCORE_URLS is not valid: {urls}", $"ASPNETCORE_URLS 格式不正確：{urls}"));
    }
}
