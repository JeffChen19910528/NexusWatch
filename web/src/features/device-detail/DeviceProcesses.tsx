import { Typography } from 'antd';
import { DataTable } from '../../components/DataTable';
import { QueryState } from '../../components/QueryState';
import { bytes, dateTime, MISSING, metricValue } from '../../lib/format';
import { t } from '../../lib/i18n';
import { useData } from '../../lib/useData';

interface Snapshot {
  collectedAt: string | null;
  items: Array<{ pid: number; name: string; cpuPercent: number | null; workingSetBytes: number | null; threads: number | null }>;
}

export function DeviceProcesses({ deviceId }: { deviceId: string }) {
  const query = useData<Snapshot>(`/devices/${deviceId}/processes`);
  return (
    <QueryState query={query} isEmpty={(d) => d.items.length === 0} emptyText={t('No process snapshot has been received.')}>
      {(d) => (
        <>
          <Typography.Paragraph type="secondary">{t('Top processes, collected {time}.', { time: dateTime(d.collectedAt) })}</Typography.Paragraph>
          <DataTable rowKey="pid" dataSource={d.items} pagination={{ pageSize: 25 }} columns={[
            { title: 'PID', dataIndex: 'pid', sorter: (a, b) => a.pid - b.pid },
            { title: t('Name'), dataIndex: 'name', sorter: (a, b) => a.name.localeCompare(b.name) },
            { title: 'CPU', dataIndex: 'cpuPercent', align: 'right', defaultSortOrder: 'descend', sorter: (a, b) => (a.cpuPercent ?? -1) - (b.cpuPercent ?? -1), render: (v: number | null) => metricValue(v, 'percent') },
            { title: t('Memory'), dataIndex: 'workingSetBytes', align: 'right', sorter: (a, b) => (a.workingSetBytes ?? 0) - (b.workingSetBytes ?? 0), render: (v: number | null) => bytes(v) },
            { title: t('Threads'), dataIndex: 'threads', align: 'right', render: (v: number | null) => v ?? MISSING },
          ]} />
        </>
      )}
    </QueryState>
  );
}
