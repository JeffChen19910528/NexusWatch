using Microsoft.Extensions.Options;
using NexusWatch.Agent.Core;
using NexusWatch.Agent.Linux;
using NexusWatch.Contracts;

if (!OperatingSystem.IsLinux())
{
    Console.Error.WriteLine("This agent runs on Linux. Use NexusWatch.Agent.Windows on Windows.");
    return 1;
}

var builder = Host.CreateApplicationBuilder(args);
// Optional machine-level configuration written by the installer; environment variables still take precedence.
var configFile = Environment.GetEnvironmentVariable("NEXUSWATCH_AGENT_CONFIG") ?? "/etc/nexuswatch-agent/appsettings.json";
builder.Configuration.AddJsonFile(configFile, optional: true).AddEnvironmentVariables().AddCommandLine(args);
builder.Services.AddSystemd();

builder.Services.AddNexusAgent(builder.Configuration,
    Environment.GetEnvironmentVariable("STATE_DIRECTORY") ?? "/var/lib/nexuswatch-agent");
builder.Services.AddSingleton<IPlatformInfo, LinuxPlatform>();
builder.Services.AddSingleton<ICredentialProtector, FileModeProtector>();
builder.Services.AddSingleton(new LinuxPaths());
builder.Services.AddSingleton<ICommandRunner, CommandRunner>();
builder.Services.AddSingleton<INetworkCounterSource, LinuxNetworkSource>();
builder.Services.AddSingleton<ICollector, LinuxSystemCollector>();
builder.Services.AddSingleton<ICollector, LinuxDiskCollector>();
builder.Services.AddSingleton<ICollector, NetworkCollector>();
builder.Services.AddSingleton<ICollector, ProcessCollector>();
builder.Services.AddSingleton<ICollector, SystemdServiceCollector>();
builder.Services.AddSingleton<ICollector>(sp => sp.GetRequiredService<IOptions<AgentOptions>>().Value.CollectEvents
    ? new JournalEventCollector(sp.GetRequiredService<ICommandRunner>(), sp.GetRequiredService<TimeProvider>())
    : new DisabledCollector("events", "Event collection is disabled in the agent configuration."));

await builder.Build().RunAsync();
return 0;

namespace NexusWatch.Agent.Linux
{
    public sealed class LinuxPlatform : IPlatformInfo
    {
        public string Platform => "linux";
    }

    /// <summary>Linux has no per-service keystore by default; confidentiality comes from the 0600 file mode and the dedicated account.</summary>
    public sealed class FileModeProtector : ICredentialProtector
    {
        public byte[] Protect(byte[] data) => data;
        public byte[] Unprotect(byte[] data) => data;
    }
}
