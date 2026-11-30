using NexusWatch.Server.Services;

namespace NexusWatch.Server.Hosting;

public static class BackgroundServices
{
    /// <summary>Workers assume a single server instance. Tests disable them and call the services directly.</summary>
    public static void AddNexusWorkersAndHealth(this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton<WorkerHealth>();
        if (config.GetValue("Workers:Enabled", true))
        {
            services.AddHostedService<MonitoringWorker>();
            services.AddHostedService<AgentlessWorker>();
            services.AddHostedService<NotificationWorker>();
            services.AddHostedService<RollupWorker>();
            services.AddHostedService<RetentionWorker>();
        }

        services.AddHealthChecks()
            .AddCheck<DatabaseHealth>("database", tags: ["ready"])
            .AddCheck<WorkerHealth>("workers", tags: ["ready"]);
    }
}
