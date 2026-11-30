import type { DeviceStatus, Health } from '../../api/types';

export interface TopologyNode {
  id: string; name: string; type: string; status: DeviceStatus; health: Health; hostname?: string; ipAddresses?: string;
  environment?: string; department?: string; location?: string; group?: string; tags: string[];
}
export interface Relationship { id: string; sourceDeviceId: string; targetDeviceId: string; kind: string; origin: string }
export interface TopologyVm { id: string; name: string; powerState: string; hostDeviceId: string; hypervisor: string }
export interface Topology { nodes: TopologyNode[]; relationships: Relationship[]; virtualMachines: TopologyVm[] }
