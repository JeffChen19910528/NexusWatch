using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using NexusWatch.Agent.Core;
using NexusWatch.Agent.Windows;
using NexusWatch.Contracts;

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("This agent runs on Windows. Use NexusWatch.Agent.Linux on Linux.");
    return 1;
}

// A Windows Service starts in System32, so configuration is resolved relative to the executable.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });
var dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NexusWatch", "Agent");
// Machine-level configuration written by the installer; environment variables still take precedence.
var configFile = Environment.GetEnvironmentVariable("NEXUSWATCH_AGENT_CONFIG") ?? Path.Combine(dataDirectory, "appsettings.json");
builder.Configuration.AddJsonFile(configFile, optional: true).AddEnvironmentVariables().AddCommandLine(args);
builder.Services.AddWindowsService(o => o.ServiceName = "NexusWatchAgent");

builder.Services.AddNexusAgent(builder.Configuration, dataDirectory);
builder.Services.AddSingleton<IPlatformInfo, WindowsPlatform>();
builder.Services.AddSingleton<ICredentialProtector, DpapiProtector>();
builder.Services.AddSingleton<INetworkCounterSource, WindowsNetworkSource>();
builder.Services.AddSingleton<IWindowsServiceSource, WmiServiceSource>();
builder.Services.AddSingleton<IIisEnvironment, WindowsIisEnvironment>();
builder.Services.AddSingleton<IHyperVSource, WmiHyperVSource>();
builder.Services.AddSingleton<ICollector, WindowsSystemCollector>();
builder.Services.AddSingleton<ICollector, WindowsDiskCollector>();
builder.Services.AddSingleton<ICollector, NetworkCollector>();
builder.Services.AddSingleton<ICollector, ProcessCollector>();
builder.Services.AddSingleton<ICollector, WindowsServiceCollector>();
builder.Services.AddSingleton<ICollector, IisCollector>();
builder.Services.AddSingleton<ICollector, IisLogCollector>();
builder.Services.AddSingleton<ICollector, HyperVCollector>();
builder.Services.AddSingleton<ICollector>(sp => sp.GetRequiredService<IOptions<AgentOptions>>().Value.CollectEvents
    ? new WindowsEventCollector(sp.GetRequiredService<TimeProvider>())
    : new DisabledCollector("events", "Event collection is disabled in the agent configuration."));

await builder.Build().RunAsync();
return 0;

namespace NexusWatch.Agent.Windows
{
    public sealed class WindowsPlatform : IPlatformInfo
    {
        public string Platform => "windows";
    }

    /// <summary>
    /// DPAPI bound to the account running the agent. A copied file is useless on another machine or to another user.
    /// </summary>
    public sealed class DpapiProtector : ICredentialProtector
    {
        private static readonly byte[] Entropy = "NexusWatch.Agent.v1"u8.ToArray();
        public byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);
        public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
    }
}
