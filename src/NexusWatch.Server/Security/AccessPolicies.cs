namespace NexusWatch.Server.Security;

/// <summary>Policy names shared by the endpoints that apply them and the startup code that defines them.</summary>
public static class AccessPolicies
{
    /// <summary>Authorization policy for calls authenticated with an agent credential.</summary>
    public const string Agent = "agent";

    public const string LoginRateLimit = "login";
    public const string RegisterRateLimit = "register";
    public const string AgentRateLimit = "agent";
}
