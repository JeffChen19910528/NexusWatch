import { Typography } from 'antd';
import type { Collector, Unavailable } from '../../api/types';
import { DataTable } from '../../components/DataTable';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { t } from '../../lib/i18n';

export function CollectorList({ collectors }: { collectors: Collector[] }) {
  return (
    <DataTable<Collector> rowKey="collector" dataSource={collectors} pagination={false}
      expandable={{
        rowExpandable: (c) => (c.unavailable?.length ?? 0) > 0,
        expandedRowRender: (c) => <UnavailableList items={c.unavailable ?? []} />,
      }}
      columns={[
        { title: t('Collector'), dataIndex: 'collector' },
        { title: t('State'), dataIndex: 'state', render: (v: string) => <StatusTag value={v} /> },
        { title: t('Diagnostic'), dataIndex: 'message', render: (v?: string) => <div style={{ whiteSpace: 'normal', maxWidth: 520 }}>{v ?? ''}</div> },
        { title: t('Last success'), dataIndex: 'lastSuccess', render: (v?: string) => <Timestamp value={v} /> },
        { title: t('Last attempt'), dataIndex: 'lastAttempt', render: (v: string) => <Timestamp value={v} /> },
      ]} />
  );
}

export function UnavailableList({ items }: { items: Unavailable[] }) {
  return (
    <ul style={{ margin: 0, paddingLeft: 18 }}>
      {items.map((u, i) => (
        <li key={i}><Typography.Text code>{u.metric}</Typography.Text> {u.target ? `(${u.target}) ` : ''}<b>{t(u.state)}</b>: {u.message}</li>
      ))}
    </ul>
  );
}
