import { useData } from '../../lib/useData';

export function useDeviceOptions() {
  const { data } = useData<{ items: Array<{ device: { id: string; name: string } }> }>('/devices', { pageSize: 200 });
  return (data?.items ?? []).map((r) => ({ value: r.device.id, label: r.device.name }));
}
