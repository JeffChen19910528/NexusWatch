import { Card } from 'antd';
import { DataTable } from '../../components/DataTable';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { bytes, MISSING, percent } from '../../lib/format';
import { t } from '../../lib/i18n';
import { useData } from '../../lib/useData';

interface Pool {
  deviceId: string; deviceName: string; name: string; state: string; identityType?: string; identityUser?: string; runtimeVersion?: string;
  pipelineMode?: string; collectedAt: string; workers: Array<{ pid: number; workingSetBytes?: number; cpuPercent?: number }>;
}

const identity = (pool: Pool) => pool.identityType
  ? `${pool.identityType}${pool.identityUser ? ` (${pool.identityUser})` : ''}` : t('Not readable');

const workers = (pool: Pool) => pool.workers.length === 0
  ? t('None running')
  : pool.workers.map((w) => <div key={w.pid}>PID {w.pid}: {bytes(w.workingSetBytes)}, CPU {percent(w.cpuPercent)}</div>);

export function IisPools({ deviceId }: { deviceId?: string }) {
  const query = useData<Pool[]>('/iis/application-pools', { deviceId });
  return (
    <Card size="small" title={t('Application pools')}>
      <QueryState query={query} isEmpty={(d) => d.length === 0} emptyText={t('No application pool data has been collected.')}>
        {(data) => (
          <DataTable<Pool> rowKey={(r) => r.deviceId + r.name} dataSource={data} columns={[
            { title: t('Pool'), dataIndex: 'name' }, { title: t('Server'), dataIndex: 'deviceName' },
            { title: t('State'), dataIndex: 'state', render: (v: string) => <StatusTag value={v} /> },
            { title: t('Identity'), render: (_, r) => identity(r) },
            { title: t('Runtime / pipeline'), render: (_, r) => r.pipelineMode ? `${r.runtimeVersion || t('No managed code')} / ${r.pipelineMode}` : MISSING },
            { title: t('Worker processes'), render: (_, r) => workers(r) },
            { title: t('Collected'), dataIndex: 'collectedAt', render: (v: string) => <Timestamp value={v} /> },
          ]} />
        )}
      </QueryState>
    </Card>
  );
}
