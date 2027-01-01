import { Card, Segmented, Space } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { DataTable } from '../../components/DataTable';
import { StatusTag } from '../../components/StatusTag';
import { msg, t } from '../../lib/i18n';
import { labelled } from '../../lib/options';
import type { TopologyNode } from './types';

const GROUPINGS: Record<string, { label: string; keys: (n: TopologyNode) => string[] }> = {
  environment: { label: msg('environment'), keys: (n) => [n.environment || t('No environment')] },
  department: { label: msg('department'), keys: (n) => [n.department || t('No department')] },
  location: { label: msg('location'), keys: (n) => [n.location || t('No location')] },
  group: { label: msg('group'), keys: (n) => [n.group || t('No group')] },
  tag: { label: msg('tag'), keys: (n) => (n.tags.length ? n.tags : [t('Untagged')]) },
};

function grouped(nodes: TopologyNode[], grouping: string) {
  const groups = new Map<string, TopologyNode[]>();
  for (const node of nodes) {
    for (const key of GROUPINGS[grouping]!.keys(node)) {
      const members = groups.get(key);
      if (members) members.push(node);
      else groups.set(key, [node]);
    }
  }
  return [...groups.entries()].sort();
}

/** The devices behind the graph, grouped the way the user chooses. */
export function TopologyInventory({ nodes }: { nodes: TopologyNode[] }) {
  const [grouping, setGrouping] = useState('environment');
  return (
    <>
      <Space wrap><span>{t('Group inventory by')}</span>
        <div style={{ maxWidth: 'calc(100vw - 48px)', overflowX: 'auto' }}>
          <Segmented value={grouping} onChange={(v) => setGrouping(String(v))}
            options={labelled(Object.entries(GROUPINGS).map(([value, g]) => [value, g.label] as const))} />
        </div></Space>
      {grouped(nodes, grouping).map(([key, members]) => (
        <Card key={key} size="small" title={`${key} (${members.length})`}>
          <DataTable<TopologyNode> rowKey="id" dataSource={members} pagination={{ pageSize: 10, hideOnSinglePage: true }} columns={[
            { title: t('Name'), render: (_, r) => <Link to={`/devices/${r.id}`}>{r.name}</Link> },
            { title: t('Type'), dataIndex: 'type', render: (v: string) => t(v) },
            { title: t('Status'), dataIndex: 'status', render: (v: string) => <StatusTag value={v} /> },
            { title: t('Hostname'), dataIndex: 'hostname' }, { title: t('IP addresses'), dataIndex: 'ipAddresses', render: (v?: string) => <div style={{ maxWidth: 320, whiteSpace: 'normal' }}>{v}</div> },
          ]} />
        </Card>
      ))}
    </>
  );
}
