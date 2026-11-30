import { Button, Popconfirm, Space, Tag } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import type { Collector, Paged } from '../../api/types';
import { DataTable } from '../../components/DataTable';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { useApp } from '../../lib/appContext';
import { MISSING } from '../../lib/format';
import { t } from '../../lib/i18n';
import { useAction, useData } from '../../lib/useData';
import { CollectorList } from '../collectors/CollectorList';

export interface AgentRow {
  id: string; deviceId: string; deviceName: string; deviceStatus: string; platform: string; version: string; registeredAt: string;
  lastHeartbeat?: string; lastSuccessfulCollection?: string; revokedAt?: string; rotationRequested: boolean; bufferedBatches: number;
  droppedBatches: number; collectionIntervalSeconds?: number; certificateBound: boolean; collectors: Collector[];
}

function CollectorSummary({ collectors }: { collectors: Collector[] }) {
  const bad = collectors.filter((c) => c.state !== 'Ok' && c.state !== 'NotConfigured').length;
  return bad ? <Tag color="orange">{t('{count} need attention', { count: bad })}</Tag> : <Tag color="green">{t('All reporting')}</Tag>;
}

function AgentRowActions({ agent, onEditPolicy }: { agent: AgentRow; onEditPolicy: () => void }) {
  const action = useAction();
  if (agent.revokedAt) return null;
  return (
    <Space>
      <Button size="small" onClick={onEditPolicy}>{t('Policy')}</Button>
      <Button size="small" disabled={agent.rotationRequested}
        onClick={() => action.mutate({ method: 'post', url: `/agents/${agent.id}/rotate`, success: t('The agent rotates its credential at the next heartbeat') })}>
        {agent.rotationRequested ? t('Rotation pending') : t('Rotate credential')}
      </Button>
      <Popconfirm title={t('Revoke this agent?')} description={t('It immediately loses access and must be enrolled again.')} okButtonProps={{ danger: true }} okText={t('Revoke')}
        onConfirm={() => action.mutate({ method: 'post', url: `/agents/${agent.id}/revoke`, success: t('Agent revoked') })}><Button size="small" danger>{t('Revoke')}</Button></Popconfirm>
    </Space>
  );
}

export function AgentTable({ onEditPolicy }: { onEditPolicy: (agent: AgentRow) => void }) {
  const { can } = useApp();
  const [page, setPage] = useState(1);
  const query = useData<Paged<AgentRow>>('/agents', { page, pageSize: 25 });
  return (
    <QueryState query={query} isEmpty={(d) => d.total === 0} emptyText={t('No agents are enrolled. Create an enrollment token and run the installer on the target server.')}>
      {(data) => (
        <DataTable<AgentRow> rowKey="id" dataSource={data.items}
          pagination={{ current: data.page, pageSize: data.pageSize, total: data.total, onChange: setPage, showSizeChanger: false }}
          expandable={{ expandedRowRender: (r) => <CollectorList collectors={r.collectors} /> }}
          columns={[
            { title: t('Device'), render: (_, r) => <Link to={`/devices/${r.deviceId}`}>{r.deviceName}</Link> },
            { title: t('Platform'), dataIndex: 'platform' }, { title: t('Version'), dataIndex: 'version' },
            { title: t('State'), render: (_, r) => r.revokedAt ? <Tag color="red">{t('Revoked')}</Tag> : <StatusTag value={r.deviceStatus} /> },
            { title: t('Collectors'), render: (_, r) => <CollectorSummary collectors={r.collectors} /> },
            { title: t('Last heartbeat'), dataIndex: 'lastHeartbeat', render: (v?: string) => <Timestamp value={v} /> },
            { title: t('Last collection'), dataIndex: 'lastSuccessfulCollection', render: (v?: string) => <Timestamp value={v} /> },
            { title: t('Buffered / dropped'), render: (_, r) => `${r.bufferedBatches} / ${r.droppedBatches}` },
            { title: t('Interval'), render: (_, r) => r.collectionIntervalSeconds ? `${r.collectionIntervalSeconds}s` : t('Agent default') },
            { title: t('Certificate'), render: (_, r) => r.certificateBound ? t('Bound') : MISSING },
            ...(can('agents.manage') ? [{ title: t('Actions'), render: (_: unknown, r: AgentRow) => <AgentRowActions agent={r} onEditPolicy={() => onEditPolicy(r)} /> }] : []),
          ]} />
      )}
    </QueryState>
  );
}
