using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusWatch.Contracts;

namespace NexusWatch.Agent.Core;

public static class AgentHosting
{
    /// <summary>Registers the platform-independent pipeline. The platform adds collectors and a credential protector.</summary>
    public static IServiceCollection AddNexusAgent(this IServiceCollection services, IConfiguration configuration, string defaultStateDirectory)
    {
        services.Configure<AgentOptions>(configuration.GetSection(AgentOptions.Section));
        services.PostConfigure<AgentOptions>(o =>
        {
            if (string.IsNullOrWhiteSpace(o.StateDirectory)) o.StateDirectory = defaultStateDirectory;
        });
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<AgentState>();
        services.AddSingleton<ICredentialStore>(sp => new FileCredentialStore(
            sp.GetRequiredService<IOptions<AgentOptions>>().Value.StateDirectory, sp.GetRequiredService<ICredentialProtector>()));
        services.AddSingleton<AgentSession>();
        services.AddSingleton(sp =>
        {
            var o = sp.GetRequiredService<IOptions<AgentOptions>>().Value;
            return new DiskBuffer(Path.Combine(o.StateDirectory, "buffer"), o.BufferMaxBatches, o.BufferMaxMegabytes * 1024L * 1024,
                sp.GetRequiredService<ILogger<DiskBuffer>>());
        });
        services.AddSingleton(sp =>
        {
            var o = sp.GetRequiredService<IOptions<AgentOptions>>().Value;
            var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AllowAutoRedirect = false };
            if (!string.IsNullOrWhiteSpace(o.ClientCertificatePath))
                handler.SslOptions.ClientCertificates =
                    [X509CertificateLoader.LoadPkcs12FromFile(o.ClientCertificatePath, o.ClientCertificatePassword)];
            var http = new HttpClient(handler) { BaseAddress = o.ValidateServerUrl(), Timeout = TimeSpan.FromSeconds(30) };
            return new ServerClient(http, sp.GetRequiredService<AgentSession>(), sp.GetRequiredService<ILogger<ServerClient>>());
        });
        services.AddSingleton<IMetricPublisher>(sp => sp.GetRequiredService<ServerClient>());
        services.AddSingleton<IAgentControlChannel>(sp => sp.GetRequiredService<ServerClient>());
        services.AddSingleton<AgentRegistrar>();
        services.AddSingleton<CollectionRunner>();
        services.AddHostedService<CollectionService>();
        services.AddHostedService<DeliveryService>();
        services.AddHostedService<HeartbeatService>();
        return services;
    }
}
