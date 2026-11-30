namespace NexusWatch.Agent.Core;

public sealed class AgentOptions
{
    public const string Section = "Agent";

    public string ServerUrl { get; set; } = "";
    /// <summary>Single-use token for first registration. Prefer <see cref="EnrollmentTokenFile"/>.</summary>
    public string? EnrollmentToken { get; set; }
    /// <summary>File holding the single-use token; deleted after successful registration.</summary>
    public string? EnrollmentTokenFile { get; set; }
    /// <summary>Holds the protected credential and the offline buffer.</summary>
    public string StateDirectory { get; set; } = "";
    public int CollectionIntervalSeconds { get; set; } = 30;
    public int BufferMaxBatches { get; set; } = 2880;
    public int BufferMaxMegabytes { get; set; } = 100;
    public int CollectorTimeoutSeconds { get; set; } = 30;
    /// <summary>Plain HTTP to a non-loopback server is refused unless this is set. Never set it in production.</summary>
    public bool AllowInsecureHttp { get; set; }
    /// <summary>Optional PFX client certificate for certificate binding.</summary>
    public string? ClientCertificatePath { get; set; }
    public string? ClientCertificatePassword { get; set; }
    /// <summary>Services to watch in addition to those selected in the server UI.</summary>
    public List<string> WatchedServices { get; set; } = [];
    public bool CollectProcesses { get; set; } = true;
    public int TopProcessCount { get; set; } = 100;
    public bool CollectEvents { get; set; } = true;
    public IisOptions Iis { get; set; } = new();
    public bool HyperVEnabled { get; set; } = true;

    public sealed class IisOptions
    {
        public bool Enabled { get; set; } = true;
        /// <summary>Folders containing W3SVC{id} log directories. Empty disables log analysis.</summary>
        public List<string> LogDirectories { get; set; } = [];
    }

    public Uri ValidateServerUrl()
    {
        if (!Uri.TryCreate(ServerUrl.TrimEnd('/') + "/", UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Agent:ServerUrl must be an absolute https URL.");
        if (uri.Scheme == "http" && !uri.IsLoopback && !AllowInsecureHttp)
            throw new InvalidOperationException(
                "Agent:ServerUrl must use HTTPS. Plain HTTP would expose the agent credential on the network.");
        return uri;
    }
}
