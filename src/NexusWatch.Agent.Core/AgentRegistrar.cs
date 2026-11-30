using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Core;

/// <summary>Exchanges a one-time enrollment token for the agent's identity, retrying until it succeeds.</summary>
public sealed class AgentRegistrar(
    IAgentControlChannel server, AgentSession session, IOptions<AgentOptions> options, IPlatformInfo platform,
    ILogger<AgentRegistrar> logger)
{
    public async Task EnsureRegisteredAsync(CancellationToken ct)
    {
        var backoff = new ExponentialBackoff(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(10));
        while (session.Identity is null)
        {
            try
            {
                await RegisterAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var wait = backoff.Next();
                logger.LogError("Registration failed: {Reason}. Retrying in {Seconds:0} s", ex.GetBaseException().Message, wait.TotalSeconds);
                await Task.Delay(wait, ct);
            }
        }
    }

    private async Task RegisterAsync(CancellationToken ct)
    {
        var token = await ReadTokenAsync(ct);
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("No enrollment token. Create one in the UI (Agent Management) and set Agent:EnrollmentTokenFile.");

        session.Update(await server.RegisterAsync(new RegisterRequest(token, Environment.MachineName, platform.Platform,
            AgentInfo.Version, RuntimeInformation.OSDescription, AgentInfo.IpAddresses()), ct));
        logger.LogInformation("Registered as agent {AgentId}", session.Identity!.AgentId);
        TryDeleteTokenFile(options.Value.EnrollmentTokenFile);
    }

    private async Task<string?> ReadTokenAsync(CancellationToken ct)
    {
        var file = options.Value.EnrollmentTokenFile;
        return !string.IsNullOrWhiteSpace(file) && File.Exists(file)
            ? (await File.ReadAllTextAsync(file, ct)).Trim()
            : options.Value.EnrollmentToken;
    }

    private void TryDeleteTokenFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not delete the used enrollment token file {Path}: {Reason}", path, ex.Message);
        }
    }
}
