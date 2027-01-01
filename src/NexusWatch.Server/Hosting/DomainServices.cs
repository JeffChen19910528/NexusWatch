using NexusWatch.Core;
using NexusWatch.Monitoring;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Hosting;

/// <summary>Registration of the services behind the API and the background workers, grouped by area.</summary>
public static class DomainServices
{
    public static IServiceCollection AddNexusServices(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(sp => new ServerStartTime(sp.GetRequiredService<TimeProvider>().GetUtcNow()));
        services.AddSingleton<IRealtimeNotifier, SignalRNotifier>();
        services.AddSingleton<HubSessions>();
        services.AddScoped<SettingsService>();
        services.AddScoped<AuditService>();

        return services.AddAlerting().AddNotifications().AddMetricsAndInventory().AddAgentManagement()
            .AddAgentlessMonitoring().AddConfigurationServices().AddReporting();
    }

    private static IServiceCollection AddAlerting(this IServiceCollection services) => services
        .AddSingleton<IAlertEvaluator, ThresholdAlertEvaluator>()
        .AddScoped<AlertEngine>()
        .AddScoped<AlertActionService>()
        .AddScoped<DeviceHealthService>()
        .AddScoped<SeriesRetirementService>();

    private static IServiceCollection AddNotifications(this IServiceCollection services) => services
        .AddScoped<NotificationService>()
        .AddScoped<IAlertNotificationQueue, NotificationQueue>()
        .AddScoped<NotificationGateway>()
        .AddScoped<ChannelTester>()
        .AddScoped<INotificationSender, EmailSender>()
        .AddScoped<INotificationSender, WebhookSender>()
        .AddScoped<INotificationSender, DashboardSender>();

    private static IServiceCollection AddMetricsAndInventory(this IServiceCollection services) => services
        .AddScoped<MetricWriter>()
        .AddScoped<AgentSeriesLimiter>()
        .AddScoped<HistoryService>()
        .AddScoped<DataMaintenanceService>()
        .AddScoped<InventoryService>()
        .AddScoped<DeviceSnapshotStore>()
        .AddScoped<NetworkInterfaceStore>()
        .AddScoped<ServiceInventoryStore>()
        .AddScoped<IisInventoryStore>()
        .AddScoped<HypervisorStore>()
        .AddScoped<DeviceEventStore>();

    private static IServiceCollection AddAgentManagement(this IServiceCollection services) => services
        .AddScoped<AgentEnrollmentService>()
        .AddScoped<AgentCredentialService>()
        .AddScoped<AgentHeartbeatService>()
        .AddScoped<MetricIngestionService>();

    private static IServiceCollection AddAgentlessMonitoring(this IServiceCollection services) => services
        .AddSingleton<IProbeRunner, ProbeRunner>()
        .AddSingleton<ISnmpClient, SnmpClient>()
        .AddSingleton<IHypervisorProvider>(_ => new VSphereProvider())
        .AddSingleton<SnmpState>()
        .AddSingleton<AgentlessMonitor>()
        .AddKeyedScoped<IAgentlessCheck, ProbeCheck>(AgentlessCheckKind.Probe)
        .AddKeyedScoped<IAgentlessCheck, SnmpPollCheck>(AgentlessCheckKind.Snmp)
        .AddKeyedScoped<IAgentlessCheck, HypervisorCheck>(AgentlessCheckKind.Hypervisor)
        .AddScoped<DeviceStatusService>();

    private static IServiceCollection AddConfigurationServices(this IServiceCollection services) => services
        .AddScoped<DeviceService>()
        .AddScoped<ProbeConfigurationService>()
        .AddScoped<SnmpConfigurationService>()
        .AddScoped<HypervisorConfigurationService>()
        .AddScoped<ServiceWatchService>();

    private static IServiceCollection AddReporting(this IServiceCollection services) => services
        .AddScoped<DeviceListQuery>()
        .AddScoped<OverviewQuery>()
        .AddScoped<AlertFrequencyQuery>()
        .AddScoped<ServiceListQuery>()
        .AddScoped<AvailabilityQuery>()
        .AddScoped<CapacityReports>()
        .AddScoped<IisStatisticsQuery>()
        .AddScoped<DatabaseStatusQuery>()
        .AddScoped<TopologyService>();
}
