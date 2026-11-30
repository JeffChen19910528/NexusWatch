import { Button, Popconfirm, Select, Space } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import type { Paged } from '../../api/types';
import { DataTable } from '../../components/DataTable';
import { EntityForm } from '../../components/EntityForm';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { useApp } from '../../lib/appContext';
import { MISSING, percent } from '../../lib/format';
import { t } from '../../lib/i18n';
import { choices } from '../../lib/options';
import { useAction, useData } from '../../lib/useData';
import { useDeviceOptions } from '../devices/useDeviceOptions';
import { ProbeHistory } from './ProbeHistory';
import { PROBE_TYPES, probeFields } from './probeFields';

export interface Probe {
  id: string; deviceId: string; deviceName: string; name: string; type: string; target: string; port?: number; expectation?: string;
  intervalSeconds: number; timeoutMs: number; retries: number; enabled: boolean; lastRun?: string; lastUp?: boolean; lastResponseMs?: number;
  lastPacketLossPercent?: number; lastMessage?: string; lastSuccess?: string; availability24h: number | null; dimensionKey: string;
}

export function ProbeTable() {
  const { can } = useApp();
  const devices = useDeviceOptions();
  const [page, setPage] = useState(1);
  const [type, setType] = useState<string>();
  const [editing, setEditing] = useState<Probe | 'new' | null>(null);
  const [history, setHistory] = useState<Probe | null>(null);
  const query = useData<Paged<Probe>>('/network/probes', { page, pageSize: 25, type });
  const action = useAction();
  return (
    <>
      <Space wrap style={{ marginBottom: 12 }}>
        <Select allowClear placeholder={t('All check types')} aria-label={t('Check type')} style={{ width: 160 }} value={type} onChange={(v) => { setType(v); setPage(1); }}
          options={choices(...PROBE_TYPES)} />
        {can('probes.manage') ? <Button type="primary" onClick={() => setEditing('new')}>{t('Add check')}</Button> : null}
      </Space>
      <QueryState query={query} isEmpty={(d) => d.total === 0} emptyText={t('No endpoint checks are configured. NexusWatch only checks targets you add.')}>
        {(data) => (
          <DataTable<Probe> rowKey="id" dataSource={data.items}
            pagination={{ current: data.page, pageSize: data.pageSize, total: data.total, onChange: setPage, showSizeChanger: false }}
            columns={[
              { title: t('Check'), render: (_, r) => <><Button type="link" style={{ padding: 0 }} onClick={() => setHistory(r)}>{r.name}</Button><br /><Link to={`/devices/${r.deviceId}`}>{r.deviceName}</Link></> },
              { title: t('Type'), dataIndex: 'type', render: (v: string) => t(v) },
              { title: t('Target'), render: (_, r) => `${r.target}${r.port ? `:${r.port}` : ''}` },
              { title: t('Result'), render: (_, r) => !r.lastRun ? t('Not run yet') : r.lastUp == null ? <StatusTag value="Unsupported" /> : <StatusTag value={r.lastUp ? 'Up' : 'Down'} /> },
              { title: t('Response'), align: 'right', render: (_, r) => r.lastResponseMs == null ? MISSING : `${r.lastResponseMs.toFixed(1)} ms` },
              { title: t('Packet loss'), align: 'right', render: (_, r) => percent(r.lastPacketLossPercent) },
              { title: t('Availability (24h)'), align: 'right', render: (_, r) => percent(r.availability24h, 2) },
              { title: t('Diagnostic'), dataIndex: 'lastMessage', render: (v?: string) => <div style={{ maxWidth: 300, whiteSpace: 'normal' }}>{v ?? MISSING}</div> },
              { title: t('Checked'), dataIndex: 'lastRun', render: (v?: string) => <Timestamp value={v} /> },
              { title: t('Last success'), dataIndex: 'lastSuccess', render: (v?: string) => <Timestamp value={v} /> },
              ...(can('probes.manage') ? [{
                title: t('Actions'), render: (_: unknown, r: Probe) => (
                  <Space>
                    <Button size="small" onClick={() => action.mutate({ method: 'post', url: `/network/probes/${r.id}/run`, success: t('Check executed') })}>{t('Run now')}</Button>
                    <Button size="small" onClick={() => setEditing(r)}>{t('Edit')}</Button>
                    <Popconfirm title={t('Delete this check?')} onConfirm={() => action.mutate({ method: 'delete', url: `/network/probes/${r.id}`, success: t('Check deleted') })}><Button size="small" danger>{t('Delete')}</Button></Popconfirm>
                  </Space>),
              }] : []),
            ]} />
        )}
      </QueryState>
      {history ? <ProbeHistory probe={history} onClose={() => setHistory(null)} /> : null}
      <EntityForm title={editing === 'new' ? t('Add check') : t('Edit check')} open={editing !== null} onClose={() => setEditing(null)} fields={probeFields(devices)}
        initial={editing && editing !== 'new' ? editing : { type: 'Tcp', intervalSeconds: 60, timeoutMs: 3000, retries: 1, enabled: true }}
        method={editing === 'new' ? 'post' : 'put'} url={editing && editing !== 'new' ? `/network/probes/${editing.id}` : '/network/probes'} success={t('Check saved')}
        transform={(v) => ({ ...v, enabled: v.enabled ?? true })} />
    </>
  );
}
