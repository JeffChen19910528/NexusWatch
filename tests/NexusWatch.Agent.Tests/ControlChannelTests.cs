using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NexusWatch.Agent.Core;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Tests;

/// <summary>Registration and heartbeats tested against a fake server connection, without HTTP.</summary>
public class ControlChannelTests
{
    private sealed class Store : ICredentialStore
    {
        public AgentIdentity? Identity;
        public AgentIdentity? Load() => Identity;
        public void Save(AgentIdentity identity) => Identity = identity;
    }

    private sealed class Platform : IPlatformInfo
    {
        string IPlatformInfo.Platform => "linux";
    }

    private sealed class FakeChannel : IAgentControlChannel
    {
        public RegisterRequest? Registered;
        public int Rotations;
        public Exception? HeartbeatFailure;
        public HeartbeatResponse Response = new(DateTimeOffset.UtcNow, new AgentPolicy(20, 15, ["nginx.service"]), false);

        public Task<AgentIdentity> RegisterAsync(RegisterRequest registration, CancellationToken ct)
        {
            Registered = registration;
            return Task.FromResult(new AgentIdentity(Guid.NewGuid(), Guid.NewGuid(), "secret"));
        }

        public Task<HeartbeatResponse> HeartbeatAsync(HeartbeatRequest heartbeat, CancellationToken ct) =>
            HeartbeatFailure is null ? Task.FromResult(Response) : Task.FromException<HeartbeatResponse>(HeartbeatFailure);

        public Task RotateCredentialAsync(CancellationToken ct)
        {
            Rotations++;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Registration_uses_the_token_file_once_and_then_removes_it()
    {
        using var dir = new TempDirectory();
        var tokenFile = dir.File("token");
        await File.WriteAllTextAsync(tokenFile, " one-time-token\n");
        var channel = new FakeChannel();
        var session = new AgentSession(new Store());
        var options = Options.Create(new AgentOptions { EnrollmentTokenFile = tokenFile });
        var registrar = new AgentRegistrar(channel, session, options, new Platform(), NullLogger<AgentRegistrar>.Instance);

        await registrar.EnsureRegisteredAsync(default);

        Assert.Equal(("one-time-token", "linux"), (channel.Registered!.EnrollmentToken, channel.Registered.Platform));
        Assert.NotNull(session.Identity);
        Assert.False(File.Exists(tokenFile));
    }

    [Fact]
    public async Task A_heartbeat_applies_the_policy_rotates_on_request_and_backs_off_on_failure()
    {
        using var dir = new TempDirectory();
        var channel = new FakeChannel();
        var options = Options.Create(new AgentOptions());
        var state = new AgentState(options);
        var registrar = new AgentRegistrar(channel, new AgentSession(new Store()), options, new Platform(), NullLogger<AgentRegistrar>.Instance);
        var heartbeat = new HeartbeatService(channel, registrar, state, new DiskBuffer(dir.Path, 10, 1_000_000), NullLogger<HeartbeatService>.Instance);

        Assert.Equal(TimeSpan.FromSeconds(20), await heartbeat.BeatAsync(default));
        Assert.Equal(["nginx.service"], state.Policy.WatchedServices);
        Assert.Equal(0, channel.Rotations);

        channel.Response = channel.Response with { RotateCredential = true };
        await heartbeat.BeatAsync(default);
        Assert.Equal(1, channel.Rotations);

        channel.HeartbeatFailure = new HttpRequestException("unreachable");
        var first = await heartbeat.BeatAsync(default);
        var later = first;
        for (var i = 0; i < 3; i++) later = await heartbeat.BeatAsync(default);
        Assert.True(later > first);
    }
}
