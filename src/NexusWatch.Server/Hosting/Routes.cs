using NexusWatch.Server.Api;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Hosting;

public static class Routes
{
    public static void MapNexusRoutes(this WebApplication app)
    {
        app.MapAuthApi();
        app.MapDevicesApi();
        app.MapGroupsApi();
        app.MapEventsApi();
        app.MapAgentsApi();
        app.MapAlertsApi();
        app.MapAlertRulesApi();
        app.MapNotificationChannelsApi();
        app.MapIisApi();
        app.MapVirtualizationApi();
        app.MapNetworkApi();
        app.MapProbesApi();
        app.MapServicesApi();
        app.MapMetricsApi();
        app.MapReportingApi();
        app.MapTopologyApi();
        app.MapPlatformApi();
        app.MapHub<MonitoringHub>(MonitoringHub.Path, o => o.CloseOnAuthenticationExpiration = true);

        app.MapHealthChecks("/health/live", new() { Predicate = _ => false }).AllowAnonymous().DisableRateLimiting();
        app.MapHealthChecks("/health/ready", new() { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();
        if (app.Environment.IsDevelopment()) app.MapOpenApi();

        app.Map("/api/{**rest}", () => Results.NotFound());
        app.MapFallbackToFile("index.html");
    }
}
