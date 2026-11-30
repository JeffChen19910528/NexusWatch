import { Card } from 'antd';
import { DataTable } from '../../components/DataTable';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { MISSING } from '../../lib/format';
import { t } from '../../lib/i18n';
import { useData } from '../../lib/useData';

interface Site { deviceId: string; deviceName: string; name: string; state: string; applicationPool?: string; collectedAt: string; bindings?: Array<{ protocol: string; bindingInformation: string }> }

export function IisSites({ deviceId }: { deviceId?: string }) {
  const query = useData<Site[]>('/iis/websites', { deviceId });
  return (
    <Card size="small" title={t('Websites')}>
      <QueryState query={query} isEmpty={(d) => d.length === 0}
        emptyText={t('No website inventory. It requires the agent to read IIS configuration; check the collector status above.')}>
        {(data) => (
          <DataTable<Site> rowKey={(r) => r.deviceId + r.name} dataSource={data} columns={[
            { title: t('Website'), dataIndex: 'name' }, { title: t('Server'), dataIndex: 'deviceName' },
            { title: t('State'), dataIndex: 'state', render: (v: string) => <StatusTag value={v} /> },
            { title: t('Application pool'), dataIndex: 'applicationPool' },
            { title: t('Bindings'), render: (_, r) => r.bindings?.map((b) => <div key={b.protocol + b.bindingInformation}>{b.protocol} {b.bindingInformation}</div>) ?? MISSING },
            { title: t('Collected'), dataIndex: 'collectedAt', render: (v: string) => <Timestamp value={v} /> },
          ]} />
        )}
      </QueryState>
    </Card>
  );
}
