using NexusWatch.Contracts;

namespace NexusWatch.Core;

public enum DeviceType { Server, NetworkDevice, Hypervisor, Endpoint, VirtualMachine }
public enum DeviceStatus { Unknown, Online, Offline }
public enum HealthStatus { Unknown, Healthy, Warning, Critical, Offline }
public enum Severity { Information, Warning, Critical }
public enum AlertStatus { Triggered, Acknowledged, Resolved, Suppressed }
public enum ComparisonOperator { GreaterThan, GreaterOrEqual, LessThan, LessOrEqual }
public enum ChannelType { Email, Webhook, Dashboard }
public enum NotificationStatus { Pending, Sent, Failed, RateLimited }
public enum NotificationKind { Triggered, Escalated, Recovered }
public enum ProbeType { Icmp, Tcp, Http, Dns, SqlServer }

public class MonitoredDevice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public DeviceType Type { get; set; }
    public string? Hostname { get; set; }
    public string? IpAddresses { get; set; }
    public string? Platform { get; set; }
    public string? OsDescription { get; set; }
    public string? Environment { get; set; }
    public string? Department { get; set; }
    public string? Location { get; set; }
    public string? Description { get; set; }
    public DeviceStatus Status { get; set; }
    public HealthStatus Health { get; set; }
    public DateTimeOffset? LastSeen { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public bool Enabled { get; set; } = true;
    /// <summary>Alert notifications and new alerts are suppressed until this time (maintenance window).</summary>
    public DateTimeOffset? SuppressedUntil { get; set; }
    public Guid? GroupId { get; set; }
    public DeviceGroup? Group { get; set; }
    public List<DeviceTag> Tags { get; set; } = [];
}

public class DeviceGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string? Description { get; set; }
}

public class DeviceTag
{
    public Guid DeviceId { get; set; }
    public string Tag { get; set; } = "";
}

/// <summary>Only relationships an administrator configured, or that a collector observed, are stored.</summary>
public class DeviceRelationship
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SourceDeviceId { get; set; }
    public Guid TargetDeviceId { get; set; }
    public string Kind { get; set; } = "connected_to";
    public string Origin { get; set; } = "configured";
}

public class MonitoringAgent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DeviceId { get; set; }
    public MonitoredDevice? Device { get; set; }
    public string Platform { get; set; } = "";
    public string Version { get; set; } = "";
    public DateTimeOffset RegisteredAt { get; set; }
    public DateTimeOffset? LastHeartbeat { get; set; }
    public DateTimeOffset? LastSuccessfulCollection { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public bool RotationRequested { get; set; }
    public int BufferedBatches { get; set; }
    public long DroppedBatches { get; set; }
    public string CollectorsJson { get; set; } = "[]";
    public int? CollectionIntervalSeconds { get; set; }
    /// <summary>When set, requests must also present this client certificate.</summary>
    public string? CertificateThumbprint { get; set; }
}

public class AgentCredential
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AgentId { get; set; }
    public string SecretHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? FirstUsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

public class EnrollmentToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TokenHash { get; set; } = "";
    public string Description { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public Guid? UsedByAgentId { get; set; }
    /// <summary>Binds the token to an existing inventory record instead of creating a new one.</summary>
    public Guid? DeviceId { get; set; }
    public string CreatedBy { get; set; } = "";
}

public class MetricDefinition
{
    public string Name { get; set; } = "";
    public string Unit { get; set; } = MetricUnits.Count;
}

public class MetricSample
{
    public Guid DeviceId { get; set; }
    public string Metric { get; set; } = "";
    public string DimensionKey { get; set; } = "";
    public DateTimeOffset Timestamp { get; set; }
    public double Value { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
}

public class MetricRollup
{
    public int ResolutionSeconds { get; set; }
    public Guid DeviceId { get; set; }
    public string Metric { get; set; } = "";
    public string DimensionKey { get; set; } = "";
    public DateTimeOffset BucketStart { get; set; }
    public double Min { get; set; }
    public double Max { get; set; }
    public double Sum { get; set; }
    public long Count { get; set; }
}

/// <summary>Newest sample per series, so dashboards and alerting never scan history.</summary>
public class LatestMetric
{
    public Guid DeviceId { get; set; }
    public string Metric { get; set; } = "";
    public string DimensionKey { get; set; } = "";
    public DateTimeOffset Timestamp { get; set; }
    public double Value { get; set; }
}

public class AlertRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Metric { get; set; } = "";
    public ComparisonOperator Operator { get; set; } = ComparisonOperator.GreaterOrEqual;
    public double? WarningThreshold { get; set; }
    public double? CriticalThreshold { get; set; }
    public double? InformationThreshold { get; set; }
    /// <summary>The condition must hold for this long before an alert is raised. 0 = immediately.</summary>
    public int ForSeconds { get; set; }
    public int CooldownSeconds { get; set; } = 300;
    public bool Enabled { get; set; } = true;
    public Guid? DeviceId { get; set; }
    public Guid? GroupId { get; set; }
    public string? Environment { get; set; }
    public string? Tag { get; set; }
    public string? DimensionFilter { get; set; }
}

public class Alert
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RuleId { get; set; }
    public Guid DeviceId { get; set; }
    public MonitoredDevice? Device { get; set; }
    public string RuleName { get; set; } = "";
    public string Metric { get; set; } = "";
    public string DimensionKey { get; set; } = "";
    public Severity Severity { get; set; }
    public AlertStatus Status { get; set; }
    public string Message { get; set; } = "";
    public double TriggerValue { get; set; }
    public double LastValue { get; set; }
    public double Threshold { get; set; }
    public DateTimeOffset TriggeredAt { get; set; }
    public DateTimeOffset LastEvaluatedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? ResolvedBy { get; set; }
    public DateTimeOffset? SuppressedUntil { get; set; }
    public string? Owner { get; set; }
    public int OccurrenceCount { get; set; } = 1;
    public List<AlertAcknowledgment> Acknowledgments { get; set; } = [];
}

public class AlertAcknowledgment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AlertId { get; set; }
    public string User { get; set; } = "";
    public string? Note { get; set; }
    public DateTimeOffset At { get; set; }
}

public class NotificationChannel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public ChannelType Type { get; set; }
    public bool Enabled { get; set; } = true;
    /// <summary>Email: comma separated recipients. Webhook: URL.</summary>
    public string Target { get; set; } = "";
    /// <summary>Data-protected webhook signing secret. Never returned by the API.</summary>
    public string? ProtectedSecret { get; set; }
    public Severity MinimumSeverity { get; set; } = Severity.Warning;
    public bool SendRecovery { get; set; } = true;
    public int MaxPerHour { get; set; } = 30;
}

public class NotificationHistory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ChannelId { get; set; }
    public Guid AlertId { get; set; }
    public NotificationKind Kind { get; set; }
    public NotificationStatus Status { get; set; }
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public int Attempts { get; set; }
    public string? Error { get; set; }
}

public class IisWebsite
{
    public Guid DeviceId { get; set; }
    public string Name { get; set; } = "";
    public long? SiteId { get; set; }
    public string State { get; set; } = "";
    public string? BindingsJson { get; set; }
    public string? ApplicationPool { get; set; }
    public DateTimeOffset CollectedAt { get; set; }
}

public class IisApplicationPool
{
    public Guid DeviceId { get; set; }
    public string Name { get; set; } = "";
    public string State { get; set; } = "";
    public string? IdentityType { get; set; }
    public string? IdentityUser { get; set; }
    public string? RuntimeVersion { get; set; }
    public string? PipelineMode { get; set; }
    public string WorkersJson { get; set; } = "[]";
    public DateTimeOffset CollectedAt { get; set; }
}

public class Hypervisor
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DeviceId { get; set; }
    public string Provider { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Connection settings apply to server-polled providers (vSphere) only.</summary>
    public string? Endpoint { get; set; }
    public string? Username { get; set; }
    public string? ProtectedPassword { get; set; }
    /// <summary>SHA-256 thumbprint to accept for a self-signed endpoint certificate.</summary>
    public string? CertificateThumbprint { get; set; }
    public bool Enabled { get; set; } = true;
    public int IntervalSeconds { get; set; } = 60;
    public bool Connected { get; set; }
    public string? Diagnostic { get; set; }
    public double? HostCpuUsagePercent { get; set; }
    public double? HostMemoryUsagePercent { get; set; }
    public int? HostLogicalCores { get; set; }
    public long? HostMemoryBytes { get; set; }
    public string? Version { get; set; }
    public DateTimeOffset? CollectedAt { get; set; }
}

public class VirtualMachine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid HypervisorId { get; set; }
    public Hypervisor? Hypervisor { get; set; }
    public string ExternalId { get; set; } = "";
    public string Name { get; set; } = "";
    public string PowerState { get; set; } = "";
    public int? AllocatedVcpu { get; set; }
    public long? AllocatedMemoryBytes { get; set; }
    public double? CpuUsagePercent { get; set; }
    public double? CpuUsageMhz { get; set; }
    public long? GuestMemoryUsedBytes { get; set; }
    public long? VirtualDiskCapacityBytes { get; set; }
    public double? NetworkBytesPerSec { get; set; }
    public long? UptimeSeconds { get; set; }
    public string UnavailableJson { get; set; } = "[]";
    public DateTimeOffset CollectedAt { get; set; }
}

public class NetworkInterfaceRecord
{
    public Guid DeviceId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string Status { get; set; } = "";
    public long? SpeedBitsPerSec { get; set; }
    public string? MacAddress { get; set; }
    public string? IpAddresses { get; set; }
    public string Origin { get; set; } = "agent";
    public DateTimeOffset CollectedAt { get; set; }
}

/// <summary>SNMP settings for a network device. Secrets are data-protected and never returned.</summary>
public class NetworkDevice
{
    public Guid DeviceId { get; set; }
    public MonitoredDevice? Device { get; set; }
    public string Address { get; set; } = "";
    public int Port { get; set; } = 161;
    public string Version { get; set; } = "v3";
    public bool AllowLegacyV2c { get; set; }
    public string? Username { get; set; }
    public string? AuthProtocol { get; set; }
    public string? ProtectedAuthPassword { get; set; }
    public string? PrivacyProtocol { get; set; }
    public string? ProtectedPrivacyPassword { get; set; }
    public string? ProtectedCommunity { get; set; }
    public int IntervalSeconds { get; set; } = 60;
    public int TimeoutMs { get; set; } = 3000;
    public int Retries { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public DateTimeOffset? LastPolled { get; set; }
    public bool? Reachable { get; set; }
    public string? Diagnostic { get; set; }
    public string? SystemDescription { get; set; }
}

/// <summary>An agentless availability check that the server runs.</summary>
public class MonitoredProbe
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DeviceId { get; set; }
    public MonitoredDevice? Device { get; set; }
    public string Name { get; set; } = "";
    public ProbeType Type { get; set; }
    public string Target { get; set; } = "";
    public int? Port { get; set; }
    /// <summary>DNS: record name to resolve. HTTP: expected status code.</summary>
    public string? Expectation { get; set; }
    public int IntervalSeconds { get; set; } = 60;
    public int TimeoutMs { get; set; } = 3000;
    public int Retries { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public DateTimeOffset? LastRun { get; set; }
    public bool? LastUp { get; set; }
    public double? LastResponseMs { get; set; }
    public double? LastPacketLossPercent { get; set; }
    public string? LastMessage { get; set; }
    public DateTimeOffset? LastSuccess { get; set; }
}

/// <summary>A service discovered by an agent. Only watched services produce availability metrics.</summary>
public class MonitoredService
{
    public Guid DeviceId { get; set; }
    public string Name { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public ServiceState State { get; set; }
    public string? StartMode { get; set; }
    public string? Detail { get; set; }
    public bool IsWatched { get; set; }
    public DateTimeOffset CollectedAt { get; set; }
    public DateTimeOffset? LastRunningAt { get; set; }
    /// <summary>Computed by the database from <see cref="Name"/>, and indexed, so database services are found without a scan.</summary>
    public bool IsDatabaseCandidate { get; private set; }
}

public class DeviceEvent
{
    public long Id { get; set; }
    public Guid DeviceId { get; set; }
    public string SourceKey { get; set; } = "";
    public string Source { get; set; } = "";
    public string Level { get; set; } = "";
    public string Message { get; set; } = "";
    public int? EventId { get; set; }
    public DateTimeOffset Timestamp { get; set; }
}

public class DeviceSnapshot
{
    public Guid DeviceId { get; set; }
    public string Kind { get; set; } = "";
    public string Json { get; set; } = "null";
    public DateTimeOffset CollectedAt { get; set; }
}

public class AuditLog
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }
    public string Actor { get; set; } = "";
    public string Action { get; set; } = "";
    public string TargetType { get; set; } = "";
    public string? TargetId { get; set; }
    public bool Success { get; set; } = true;
    public string? Detail { get; set; }
    public string? RemoteIp { get; set; }
}

public class DashboardLayout
{
    public string UserId { get; set; } = "";
    public string LayoutJson { get; set; } = "{}";
    public DateTimeOffset UpdatedAt { get; set; }
}

public class SystemSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public class Permission
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
}

public class RolePermission
{
    public string RoleId { get; set; } = "";
    public string PermissionName { get; set; } = "";
}
