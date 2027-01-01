namespace NexusWatch.Core.Tests;

public class DeviceStatusRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan OfflineAfter = TimeSpan.FromSeconds(90);

    [Theory]
    [InlineData(0, false, DeviceStatus.Online)]
    [InlineData(90, false, DeviceStatus.Online)]
    [InlineData(91, false, DeviceStatus.Offline)]
    [InlineData(90, true, DeviceStatus.Online)]
    [InlineData(91, true, null)]
    public void A_heartbeat_decides_by_its_age(int secondsAgo, bool warmingUp, DeviceStatus? expected) =>
        Assert.Equal(expected, DeviceStatusRules.FromHeartbeat(Now.AddSeconds(-secondsAgo), Now, OfflineAfter, warmingUp));

    [Fact]
    public void An_agent_that_never_reported_is_unknown() =>
        Assert.Equal(DeviceStatus.Unknown, DeviceStatusRules.FromHeartbeat(null, Now, OfflineAfter, false));

    [Theory]
    [InlineData(new bool[0], DeviceStatus.Unknown)]
    [InlineData(new[] { false, false }, DeviceStatus.Offline)]
    [InlineData(new[] { false, true }, DeviceStatus.Online)]
    public void Without_an_agent_any_successful_check_means_online(bool[] results, DeviceStatus expected) =>
        Assert.Equal(expected, DeviceStatusRules.FromChecks(results));
}
