import { Button, Card, Input, Typography } from 'antd';
import { useState } from 'react';
import type { Paged } from '../../api/types';
import { DataTable } from '../../components/DataTable';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { bytes, bytesPerSec, duration, MISSING, percent } from '../../lib/format';
import { t } from '../../lib/i18n';
import { useData } from '../../lib/useData';
import { UnavailableList } from '../collectors/CollectorList';
import type { Vm } from './types';

export function VmTable({ onSelect }: { onSelect: (vm: Vm) => void }) {
  const [page, setPage] = useState(1);
  const [search, setSearch] = useState('');
  const query = useData<Paged<Vm>>('/vms', { page, pageSize: 25, search: search || undefined });
  return (
    <Card size="small" title={t('Virtual machines')} extra={<Input.Search allowClear placeholder={t('Search VMs')} onSearch={(v) => { setSearch(v); setPage(1); }} />}>
      <QueryState query={query} isEmpty={(d) => d.total === 0} emptyText={t('No virtual machines have been collected.')}>
        {(data) => (
          <DataTable<Vm> rowKey="id" dataSource={data.items}
            pagination={{ current: data.page, pageSize: data.pageSize, total: data.total, onChange: setPage, showSizeChanger: false }}
            expandable={{ expandedRowRender: (r) => <><b>{t('Unavailable metrics')}</b><UnavailableList items={r.unavailable} /><Typography.Text type="secondary">{t('Identifier: {id}', { id: r.externalId })}</Typography.Text></> }}
            columns={[
              { title: 'VM', render: (_, r) => <Button type="link" style={{ padding: 0 }} onClick={() => onSelect(r)}>{r.name}</Button> },
              { title: t('Hypervisor'), render: (_, r) => <>{r.hypervisorName} {r.hypervisorConnected ? null : <StatusTag value="Stale" />}</> },
              { title: t('Power'), dataIndex: 'powerState', render: (v: string) => <StatusTag value={v} /> },
              { title: t('Allocated vCPU'), render: (_, r) => r.allocatedVcpu ?? MISSING },
              { title: t('CPU used'), render: (_, r) => percent(r.cpuUsagePercent) },
              { title: t('Allocated memory'), render: (_, r) => bytes(r.allocatedMemoryBytes) },
              { title: t('Guest memory used'), render: (_, r) => bytes(r.guestMemoryUsedBytes) },
              { title: t('Virtual disk'), render: (_, r) => bytes(r.virtualDiskCapacityBytes) },
              { title: t('Network'), render: (_, r) => bytesPerSec(r.networkBytesPerSec) },
              { title: t('Uptime'), render: (_, r) => duration(r.uptimeSeconds) },
              { title: t('Collected'), dataIndex: 'collectedAt', render: (v: string) => <Timestamp value={v} /> },
            ]} />
        )}
      </QueryState>
    </Card>
  );
}
