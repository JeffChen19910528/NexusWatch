import { useState } from 'react';
import type { Paged } from '../../api/types';
import { DataTable } from '../../components/DataTable';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { bitsPerSec } from '../../lib/format';
import { t } from '../../lib/i18n';
import { useData } from '../../lib/useData';

interface Interface {
  deviceId: string; deviceName: string; name: string; description?: string; status: string; speedBitsPerSec?: number; macAddress?: string;
  ipAddresses?: string; origin: string; collectedAt: string;
}

export function InterfaceTable({ deviceId }: { deviceId?: string }) {
  const [page, setPage] = useState(1);
  const query = useData<Paged<Interface>>('/network/interfaces', { deviceId, page, pageSize: 25 });
  return (
    <QueryState query={query} isEmpty={(d) => d.total === 0} emptyText={t('No interfaces have been reported.')}>
      {(data) => (
        <DataTable<Interface> rowKey={(r) => r.deviceId + r.name} dataSource={data.items}
          pagination={{ current: data.page, pageSize: data.pageSize, total: data.total, onChange: setPage, showSizeChanger: false, hideOnSinglePage: true }}
          columns={[
            ...(deviceId ? [] : [{ title: t('Device'), dataIndex: 'deviceName' }]),
            { title: t('Interface'), dataIndex: 'name' }, { title: t('Status'), dataIndex: 'status', render: (v: string) => <StatusTag value={v} /> },
            { title: t('Link speed'), dataIndex: 'speedBitsPerSec', render: (v?: number) => bitsPerSec(v) },
            { title: 'MAC', dataIndex: 'macAddress' },
            { title: t('Addresses'), dataIndex: 'ipAddresses', render: (v?: string) => <div style={{ maxWidth: 280, whiteSpace: 'normal' }}>{v}</div> },
            { title: t('Source'), dataIndex: 'origin' }, { title: t('Collected'), dataIndex: 'collectedAt', render: (v: string) => <Timestamp value={v} /> },
          ]} />
      )}
    </QueryState>
  );
}
