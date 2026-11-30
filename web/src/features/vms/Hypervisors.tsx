import { Button, Card, Popconfirm, Space, Typography } from 'antd';
import { Link } from 'react-router-dom';
import { DataTable } from '../../components/DataTable';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { useApp } from '../../lib/appContext';
import { bytes, MISSING, percent } from '../../lib/format';
import { t } from '../../lib/i18n';
import { useAction, useData } from '../../lib/useData';
import type { Hv } from './types';

export function Hypervisors({ onEdit }: { onEdit: (hv: Hv) => void }) {
  const { can } = useApp();
  const query = useData<Hv[]>('/hypervisors');
  const action = useAction();
  return (
    <Card size="small" title={t('Hypervisors')}>
      <QueryState query={query} isEmpty={(d) => d.length === 0} emptyText={t('No hypervisor is connected.')}>
        {(data) => (
          <DataTable<Hv> rowKey="id" dataSource={data} pagination={false} columns={[
            { title: t('Name'), render: (_, r) => <><Link to={`/devices/${r.deviceId}`}>{r.name}</Link><br /><Typography.Text type="secondary">{r.provider}{r.version ? `, ${r.version}` : ''}</Typography.Text></> },
            { title: t('Connection'), render: (_, r) => r.collectedAt ? <StatusTag value={r.connected ? 'Up' : 'Down'} /> : t('Not polled yet') },
            { title: t('Diagnostic'), dataIndex: 'diagnostic', render: (v?: string) => <div style={{ maxWidth: 320, whiteSpace: 'normal' }}>{v ?? MISSING}</div> },
            { title: t('Host CPU used'), render: (_, r) => percent(r.hostCpuUsagePercent) },
            { title: t('Host memory used'), render: (_, r) => percent(r.hostMemoryUsagePercent) },
            { title: t('Host capacity'), render: (_, r) => t('{threads} threads, {memory}', { threads: r.hostLogicalCores ?? MISSING, memory: bytes(r.hostMemoryBytes) }) },
            { title: t('VMs'), dataIndex: 'vmCount' },
            { title: t('Collected'), dataIndex: 'collectedAt', render: (v?: string) => <Timestamp value={v} /> },
            ...(can('probes.manage') ? [{
              title: t('Actions'), render: (_: unknown, r: Hv) => (
                <Space>
                  {r.endpoint ? <Button size="small" onClick={() => onEdit(r)}>{t('Edit')}</Button> : null}
                  <Popconfirm title={t('Remove this hypervisor and its VM inventory?')} onConfirm={() => action.mutate({ method: 'delete', url: `/hypervisors/${r.id}`, success: t('Removed') })}><Button size="small" danger>{t('Remove')}</Button></Popconfirm>
                </Space>),
            }] : []),
          ]} />
        )}
      </QueryState>
    </Card>
  );
}
