using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using NexusWatch.Contracts;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Tests;

/// <summary>The enrollment rules behind the standalone program's built-in agent.</summary>
[Collection("server")]
public class LocalAgentTests(ServerFixture server)
{
    private Task<(IssuedEnrollmentToken? Token, ServiceError? Error)> RequestAsync(string hostname, string platform = "windows") =>
        server.InScopeAsync(s => s.GetRequiredService<AgentEnrollmentService>().CreateLocalTokenAsync(hostname, platform, default));

    private async Task<RegisterResponse> RegisterAsync(string token, string hostname)
    {
        var response = await server.CreateClient().PostAsJsonAsync("/api/v1/agents/register",
            new RegisterRequest(token, hostname, "windows", "1.0.0", "test os", []), Api.Json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RegisterResponse>(Api.Json))!;
    }

    [Fact]
    public async Task No_second_agent_is_enrolled_and_a_revoked_one_is_replaced_on_the_same_device()
    {
        var host = "LOCAL-" + Guid.NewGuid().ToString("N")[..8];
        var (first, error) = await RequestAsync(host);
        Assert.Null(error);
        var original = await RegisterAsync(first!.Token, host);

        // Even when the operating system reports the name in another case.
        var (refused, reason) = await RequestAsync(host.ToLowerInvariant());
        Assert.Null(refused);
        Assert.Equal(ErrorKind.Conflict, reason!.Kind);

        var admin = await server.SignInAsync();
        Assert.True((await admin.SendAsync(HttpMethod.Post, $"/api/v1/agents/{original.AgentId}/revoke")).IsSuccessStatusCode);

        var (second, _) = await RequestAsync(host);
        var replacement = await RegisterAsync(second!.Token, host);
        Assert.Equal(original.DeviceId, replacement.DeviceId);
        Assert.NotEqual(original.AgentId, replacement.AgentId);
    }

    [Fact]
    public async Task Another_platform_with_the_same_name_is_a_different_computer()
    {
        var host = "SHARED-" + Guid.NewGuid().ToString("N")[..8];
        var windows = await RegisterAsync((await RequestAsync(host)).Token!.Token, host);

        var (token, error) = await RequestAsync(host, "linux");

        Assert.Null(error);
        Assert.NotNull(token);
        Assert.NotEqual(Guid.Empty, windows.DeviceId);
    }
}
