namespace NexusWatch.Contracts;

public static class AgentAuth
{
    public const string Scheme = "NexusAgent";
}

public sealed record MetricSampleDto(
    string Metric,
    double Value,
    string Unit,
    DateTimeOffset Timestamp,
    Dictionary<string, string>? Dimensions = null)
{
    public static MetricSampleDto Of(string metric, double value, DateTimeOffset ts, params (string Key, string Value)[] dims) =>
        new(metric, value, MetricCatalog.Units.GetValueOrDefault(metric, MetricUnits.Count), ts,
            dims.Length == 0 ? null : dims.ToDictionary(d => d.Key, d => d.Value));
}

/// <summary>Health of one collector. Anything other than Ok must carry a diagnostic message.</summary>
public enum CollectorState { Ok, Partial, Unsupported, PermissionDenied, NotConfigured, Error }

public sealed record UnavailableMetricDto(string Metric, CollectorState State, string Message, string? Target = null);

public sealed record CollectorStatusDto(
    string Collector,
    CollectorState State,
    string? Message,
    DateTimeOffset LastAttempt,
    DateTimeOffset? LastSuccess,
    List<UnavailableMetricDto>? Unavailable = null);

public sealed record SystemInfoDto(
    string Hostname, string OsDescription, string OsVersion, string Architecture,
    int LogicalCores, double? CpuNominalMhz, string? CpuModel, long? TotalMemoryBytes, List<string> IpAddresses);

public sealed record DiskDto(
    string Name, string Kind, string? FileSystem, string? Label, long? TotalBytes, long? FreeBytes,
    string? HealthStatus, string HealthDiagnostic, string? Model = null, string? MediaType = null);

public sealed record NetworkInterfaceDto(
    string Name, string? Description, string Status, long? SpeedBitsPerSec, string? MacAddress, List<string> IpAddresses);

public sealed record ProcessDto(int Pid, string Name, double? CpuPercent, long? WorkingSetBytes, int? Threads);

public enum ServiceState { Running, Stopped, Failed, Other }

public sealed record ServiceDto(string Name, string DisplayName, ServiceState State, string? StartMode, string? Detail);

public sealed record IisBindingDto(string Protocol, string BindingInformation);

public sealed record IisSiteDto(string Name, long? Id, string State, List<IisBindingDto>? Bindings, string? ApplicationPool);

public sealed record IisWorkerDto(int Pid, long? WorkingSetBytes, double? CpuPercent);

/// <summary>Identity carries metadata only (identity type and account name), never a password.</summary>
public sealed record IisAppPoolDto(
    string Name, string State, string? IdentityType, string? IdentityUser, string? RuntimeVersion,
    string? PipelineMode, List<IisWorkerDto> Workers);

public sealed record IisInventoryDto(bool Installed, string ServerStatus, List<IisSiteDto> Sites, List<IisAppPoolDto> ApplicationPools);

public sealed record VirtualMachineDto(
    string ExternalId, string Name, string PowerState, int? AllocatedVcpu, long? AllocatedMemoryBytes,
    double? CpuUsagePercent, double? CpuUsageMhz, long? GuestMemoryUsedBytes, long? VirtualDiskCapacityBytes,
    double? NetworkBytesPerSec, long? UptimeSeconds, List<UnavailableMetricDto> Unavailable);

public sealed record HypervisorDto(
    string Provider, string Name, bool Connected, string? Diagnostic, double? HostCpuUsagePercent,
    double? HostMemoryUsagePercent, int? HostLogicalCores, long? HostMemoryBytes, string? Version,
    List<VirtualMachineDto> VirtualMachines);

/// <param name="SourceKey">Stable per-device identity used to avoid duplicate events.</param>
public sealed record DeviceEventDto(string SourceKey, string Source, string Level, string Message, DateTimeOffset Timestamp, int? EventId = null);

/// <summary>Latest-state snapshots. A null member means "not collected in this batch", not "empty".</summary>
public sealed record InventoryDto
{
    public DateTimeOffset CollectedAt { get; init; }
    public SystemInfoDto? System { get; init; }
    public List<DiskDto>? Disks { get; init; }
    public List<NetworkInterfaceDto>? NetworkInterfaces { get; init; }
    public List<ProcessDto>? Processes { get; init; }
    public List<ServiceDto>? Services { get; init; }
    public IisInventoryDto? Iis { get; init; }
    public List<HypervisorDto>? Hypervisors { get; init; }
    public List<DeviceEventDto>? Events { get; init; }
}

public sealed record MetricBatchRequest(List<MetricSampleDto> Samples, InventoryDto? Inventory = null);

public sealed record MetricBatchResponse(int Accepted, int Duplicates, int Rejected, List<string> RejectionReasons);

public sealed record RegisterRequest(string EnrollmentToken, string Hostname, string Platform, string AgentVersion, string OsDescription, List<string> IpAddresses);

public sealed record RegisterResponse(Guid AgentId, Guid DeviceId, string Secret);

public sealed record HeartbeatRequest(
    string AgentVersion, DateTimeOffset SentAt, int BufferedBatches, long DroppedBatches,
    DateTimeOffset? LastSuccessfulCollection, List<CollectorStatusDto> Collectors, List<string> IpAddresses);

public sealed record AgentPolicy(int HeartbeatIntervalSeconds, int? CollectionIntervalSeconds, List<string> WatchedServices);

public sealed record HeartbeatResponse(DateTimeOffset ServerTime, AgentPolicy Policy, bool RotateCredential);

public sealed record RotateCredentialResponse(string Secret);

public static class ProtocolLimits
{
    public const int MaxSamplesPerBatch = 5000;
    public const int MaxDimensions = 8;
    public const int MaxDimensionLength = 256;
    public const int MaxProcesses = 500;
    public const int MaxServices = 2000;
    public const int MaxEvents = 500;
    public const long MaxRequestBytes = 8 * 1024 * 1024;
}
