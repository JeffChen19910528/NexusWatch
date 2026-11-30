import type { Unavailable } from '../../api/types';

export interface Hv {
  id: string; deviceId: string; provider: string; name: string; endpoint?: string; username?: string; certificateThumbprint?: string;
  enabled: boolean; intervalSeconds: number; connected: boolean; diagnostic?: string; hostCpuUsagePercent?: number; hostMemoryUsagePercent?: number;
  hostLogicalCores?: number; hostMemoryBytes?: number; version?: string; collectedAt?: string; vmCount: number;
}

export interface Vm {
  id: string; hypervisorName: string; provider: string; deviceId: string; externalId: string; name: string; powerState: string;
  allocatedVcpu?: number; allocatedMemoryBytes?: number; cpuUsagePercent?: number; cpuUsageMhz?: number; guestMemoryUsedBytes?: number;
  virtualDiskCapacityBytes?: number; networkBytesPerSec?: number; uptimeSeconds?: number; collectedAt: string; hypervisorConnected: boolean; unavailable: Unavailable[];
}
