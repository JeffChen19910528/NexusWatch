import { Button, Card, Flex, Popconfirm, Typography } from 'antd';
import { useState } from 'react';
import { DataTable } from '../components/DataTable';
import { EntityForm } from '../components/EntityForm';
import { PageHeader } from '../components/PageHeader';
import { QueryState } from '../components/QueryState';
import { StatusTag } from '../components/StatusTag';
import { ScopeFilter } from '../features/devices/ScopeFilter';
import type { ScopeValue } from '../features/devices/ScopeFilter';
import { useDeviceOptions } from '../features/devices/useDeviceOptions';
import { TopologyGraph } from '../features/topology/TopologyGraph';
import { TopologyInventory } from '../features/topology/TopologyInventory';
import type { Relationship, Topology as Data, TopologyVm } from '../features/topology/types';
import { useApp } from '../lib/appContext';
import { t } from '../lib/i18n';
import { choices } from '../lib/options';
import { useAction, useData } from '../lib/useData';

/** Looks up a device name by id; the id itself when the device is outside the current scope. */
function nodeNames(data: Data) {
  const names = new Map(data.nodes.map((n) => [n.id, n.name]));
  return (id: string) => names.get(id) ?? id;
}

function Relationships({ data }: { data: Data }) {
  const { can } = useApp();
  const action = useAction();
  const name = nodeNames(data);
  const translated = (v: string) => t(v);
  return (
    <Card size="small" title={t('Relationships')} extra={<Typography.Text type="secondary">{t('Only configured links (solid) and hypervisor-reported VMs (dashed) are drawn.')}</Typography.Text>}>
      <TopologyGraph data={data} />
      <DataTable<Relationship> rowKey="id" dataSource={data.relationships} pagination={{ pageSize: 10, hideOnSinglePage: true }} columns={[
        { title: t('Source'), render: (_, r) => name(r.sourceDeviceId) }, { title: t('Relationship'), dataIndex: 'kind', render: translated },
        { title: t('Target'), render: (_, r) => name(r.targetDeviceId) }, { title: t('Origin'), dataIndex: 'origin', render: translated },
        ...(can('devices.write') ? [{ title: '', render: (_: unknown, r: Relationship) => <Popconfirm title={t('Remove this relationship?')} onConfirm={() => action.mutate({ method: 'delete', url: `/topology/relationships/${r.id}` })}><Button size="small" danger>{t('Remove')}</Button></Popconfirm> }] : []),
      ]} />
    </Card>
  );
}

function VmInventory({ data }: { data: Data }) {
  const name = nodeNames(data);
  if (data.virtualMachines.length === 0) return null;
  return (
    <Card size="small" title={t('Virtual machine inventory ({count})', { count: data.virtualMachines.length })}>
      <DataTable<TopologyVm> rowKey="id" dataSource={data.virtualMachines} columns={[
        { title: 'VM', dataIndex: 'name' }, { title: t('Power'), dataIndex: 'powerState', render: (v: string) => <StatusTag value={v} /> },
        { title: t('Hypervisor'), dataIndex: 'hypervisor' }, { title: t('Reported by'), render: (_, r) => name(r.hostDeviceId) },
      ]} />
    </Card>
  );
}

export default function Topology() {
  const { can } = useApp();
  const [scope, setScope] = useState<ScopeValue>({});
  const [adding, setAdding] = useState(false);
  const query = useData<Data>('/topology', { ...scope });
  const devices = useDeviceOptions();
  return (
    <>
      <PageHeader title={t('Infrastructure topology')} updatedAt={query.dataUpdatedAt} extra={
        <><ScopeFilter value={scope} onChange={setScope} />{can('devices.write') ? <Button type="primary" onClick={() => setAdding(true)}>{t('Add relationship')}</Button> : null}</>} />
      <QueryState query={query} isEmpty={(d) => d.nodes.length === 0} emptyText={t('No devices are registered.')}>
        {(data) => (
          <Flex vertical gap={16}>
            <Relationships data={data} />
            <TopologyInventory nodes={data.nodes} />
            <VmInventory data={data} />
          </Flex>
        )}
      </QueryState>
      <EntityForm title={t('Add relationship')} open={adding} onClose={() => setAdding(false)} method="post" url="/topology/relationships" success={t('Relationship added')} initial={{ kind: 'connected_to' }}
        fields={[
          { name: 'sourceDeviceId', label: t('Source device'), type: 'select', required: true, options: devices },
          { name: 'kind', label: t('Relationship'), type: 'select', required: true, options: choices('connected_to', 'depends_on', 'hosts') },
          { name: 'targetDeviceId', label: t('Target device'), type: 'select', required: true, options: devices },
        ]} />
    </>
  );
}
