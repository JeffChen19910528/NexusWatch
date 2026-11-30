export type DatabaseState = 'Up' | 'Down' | 'Unknown';

export interface DatabaseInstance {
  deviceId: string; deviceName: string; engine: string; instance: string | null; serviceName: string; displayName: string;
  state: DatabaseState; serviceState: string; detail: string | null; stale: boolean; watched: boolean; collectedAt: string; lastRunningAt: string | null;
}
export interface DatabaseEndpoint {
  probeId: string; deviceId: string; deviceName: string; name: string; engine: string; target: string; port: number | null;
  state: DatabaseState; stale: boolean; responseMs: number | null; message: string | null; checkedAt: string | null;
}
export interface PlatformDatabase {
  engine: string; name: string; version: string | null; sizeBytes: number | null; connections: number | null; maxConnections: number | null;
  startedAt: string | null; diagnostic: string | null;
}
export interface DatabaseOverview {
  generatedAt: string;
  summary: { total: number; up: number; down: number; unknown: number };
  platform: PlatformDatabase | null;
  instances: DatabaseInstance[];
  endpoints: DatabaseEndpoint[];
}
