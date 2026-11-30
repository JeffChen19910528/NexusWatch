export interface Paged<T> { items: T[]; total: number; page: number; pageSize: number }
export interface Me { email: string; roles: string[]; permissions: string[] }

export type DeviceStatus = 'Unknown' | 'Online' | 'Offline';
export type Health = 'Unknown' | 'Healthy' | 'Warning' | 'Critical' | 'Offline';
export type Severity = 'Information' | 'Warning' | 'Critical';
export type AlertStatus = 'Triggered' | 'Acknowledged' | 'Resolved' | 'Suppressed';
export type CollectorState = 'Ok' | 'Partial' | 'Unsupported' | 'PermissionDenied' | 'NotConfigured' | 'Error';

export interface Device {
  id: string; name: string; type: string; hostname?: string; ipAddresses?: string; platform?: string; osDescription?: string;
  environment?: string; department?: string; location?: string; description?: string; status: DeviceStatus; health: Health;
  lastSeen?: string; createdAt: string; enabled: boolean; suppressedUntil?: string; groupId?: string; groupName?: string; tags: string[];
}
export interface DeviceRow {
  device: Device; cpuPercent: number | null; memoryPercent: number | null; maxDiskPercent: number | null;
  receiveBytesPerSec: number | null; transmitBytesPerSec: number | null; metricsAt: string | null;
}
export interface Unavailable { metric: string; state: CollectorState; message: string; target?: string }
export interface Collector {
  collector: string; state: CollectorState; message?: string; lastAttempt: string; lastSuccess?: string; unavailable?: Unavailable[];
}
export interface Disk {
  name: string; kind: string; fileSystem?: string; label?: string; totalBytes?: number; freeBytes?: number;
  healthStatus?: string; healthDiagnostic: string; model?: string; mediaType?: string;
}
export interface SystemInfo {
  hostname: string; osDescription: string; osVersion: string; architecture: string; logicalCores: number;
  cpuNominalMhz?: number; cpuModel?: string; totalMemoryBytes?: number; ipAddresses: string[];
}
export interface DeviceDetail {
  device: Device;
  system: { collectedAt: string; data: SystemInfo } | null;
  disks: { collectedAt: string; data: Disk[] } | null;
  agents: Array<{
    id: string; platform: string; version: string; registeredAt: string; lastHeartbeat?: string; lastSuccessfulCollection?: string;
    revokedAt?: string; bufferedBatches: number; droppedBatches: number; collectors: Collector[];
  }>;
}
export interface Latest {
  metric: string; dimensionKey: string; dimensions: Record<string, string>; value: number; unit: string; timestamp: string; stale: boolean;
}
export interface HistoryResult {
  metric: string; unit: string; from: string; to: string; bucketSeconds: number; source: string; truncated: boolean;
  series: Array<{ dimensionKey: string; dimensions: Record<string, string>; points: Array<{ t: string; avg: number; min: number; max: number }> }>;
}
export interface Alert {
  id: string; ruleName: string; deviceId: string; deviceName: string; metric: string; severity: Severity; status: AlertStatus;
  message: string; triggerValue: number; lastValue: number; threshold: number; triggeredAt: string; lastEvaluatedAt: string;
  resolvedAt?: string; resolvedBy?: string; suppressedUntil?: string; owner?: string; occurrenceCount: number;
}
export interface AlertDetail {
  alert: Alert;
  acknowledgments: Array<{ user: string; note?: string; at: string }>;
  notifications: Array<{ channel: string; kind: string; status: string; createdAt: string; sentAt?: string; attempts: number; error?: string }>;
}
export interface Aggregate { value: number; devices: number; oldestSampleAt: string; newestSampleAt: string }
export interface TopItem { deviceId: string; deviceName: string; percent: number; at: string; detail: string }
export interface EventItem { id: number; deviceId: string; deviceName: string; level: string; source: string; message: string; timestamp: string }
export interface Overview {
  generatedAt: string;
  devices: { total: number; online: number; offline: number; unknown: number };
  alerts: {
    critical: number; warning: number; information: number;
    items: Array<{ id: string; deviceId: string; deviceName: string; severity: Severity; status: AlertStatus; message: string; triggeredAt: string }>;
  };
  cpuPercent: Aggregate | null; memoryPercent: Aggregate | null; storagePercent: Aggregate | null;
  receiveBytesPerSec: Aggregate | null; transmitBytesPerSec: Aggregate | null;
  iis: { up: number; total: number } | null;
  virtualization: { poweredOn: number; totalVms: number; hypervisorsConnected: number; totalHypervisors: number } | null;
  topCpu: TopItem[]; topMemory: TopItem[]; topDisk: TopItem[];
  recentEvents: EventItem[];
  health: Array<{ id: string; name: string; status: DeviceStatus; health: Health; environment?: string; lastSeen?: string }>;
}
export interface Facets { environments: string[]; tags: string[]; groups: Array<{ id: string; name: string }> }
