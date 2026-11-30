import { Button, Select, Space } from 'antd';
import { useState } from 'react';
import type { Alert, Paged } from '../../api/types';
import { DataTable } from '../../components/DataTable';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { MISSING } from '../../lib/format';
import { msg, t } from '../../lib/i18n';
import { choices, labelled } from '../../lib/options';
import { useData } from '../../lib/useData';
import { AlertActions } from './AlertActions';
import { AlertDrawer } from './AlertDrawer';

const VIEWS: Array<[string, string]> = [
  ['open', msg('Open')], ['Triggered', msg('Triggered')], ['Acknowledged', msg('Acknowledged')], ['Suppressed', msg('Suppressed')],
  ['Resolved', msg('Resolved (history)')], ['all', msg('All')],
];

export function AlertTable({ deviceId }: { deviceId?: string }) {
  const [view, setView] = useState('open');
  const [severity, setSeverity] = useState<string>();
  const [page, setPage] = useState(1);
  const [selected, setSelected] = useState<string | null>(null);
  const query = useData<Paged<Alert>>('/alerts', {
    deviceId, severity, page, pageSize: 25, open: view === 'open' ? true : undefined,
    status: view === 'open' || view === 'all' ? undefined : view,
  });
  return (
    <>
      <Space wrap style={{ marginBottom: 12 }}>
        <Select aria-label={t('Alert state')} style={{ width: 160 }} value={view} onChange={(v) => { setView(v); setPage(1); }} options={labelled(VIEWS)} />
        <Select allowClear aria-label={t('Severity')} placeholder={t('Any severity')} style={{ width: 150 }} value={severity} onChange={(v) => { setSeverity(v); setPage(1); }}
          options={choices('Critical', 'Warning', 'Information')} />
      </Space>
      <QueryState query={query}>
        {(data) => (
          <DataTable<Alert> rowKey="id" dataSource={data.items}
            pagination={{ current: data.page, pageSize: data.pageSize, total: data.total, onChange: setPage, showSizeChanger: false }}
            columns={[
              { title: t('Severity'), dataIndex: 'severity', render: (v: string) => <StatusTag value={v} /> },
              { title: t('State'), dataIndex: 'status', render: (v: string) => <StatusTag value={v} /> },
              { title: t('Alert'), dataIndex: 'message', render: (v: string, r) => <Button type="link" style={{ padding: 0, whiteSpace: 'normal', textAlign: 'left', height: 'auto' }} onClick={() => setSelected(r.id)}>{v}</Button> },
              ...(deviceId ? [] : [{ title: t('Device'), dataIndex: 'deviceName' }]),
              { title: t('Owner'), dataIndex: 'owner', render: (v?: string) => v ?? MISSING },
              { title: t('Triggered'), dataIndex: 'triggeredAt', render: (v: string) => <Timestamp value={v} /> },
              { title: t('Actions'), render: (_, r) => <AlertActions alert={r} /> },
            ]} />
        )}
      </QueryState>
      <AlertDrawer id={selected} onClose={() => setSelected(null)} />
    </>
  );
}
