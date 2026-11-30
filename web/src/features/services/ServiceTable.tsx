import { Input, Select, Space, Switch, Typography } from 'antd';
import { useState } from 'react';
import type { Paged } from '../../api/types';
import { DataTable } from '../../components/DataTable';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { useApp } from '../../lib/appContext';
import { percent } from '../../lib/format';
import { msg, t } from '../../lib/i18n';
import { choices, labelled } from '../../lib/options';
import { useAction, useData } from '../../lib/useData';

interface Service {
  deviceId: string; deviceName: string; name: string; displayName: string; state: string; startMode?: string; detail?: string;
  isWatched: boolean; collectedAt: string; lastRunningAt?: string; availability24h: number | null;
}

const WATCH_FILTERS: Array<[string, string]> = [['yes', msg('Watched only')], ['no', msg('Not watched')]];

export function ServiceTable({ deviceId }: { deviceId?: string }) {
  const { can } = useApp();
  const [page, setPage] = useState(1);
  const [search, setSearch] = useState('');
  const [state, setState] = useState<string>();
  const [watched, setWatched] = useState<string>();
  const query = useData<Paged<Service>>('/services', { deviceId, page, pageSize: 25, search: search || undefined, state, watched: watched === undefined ? undefined : watched === 'yes' });
  const action = useAction();
  return (
    <>
      <Space wrap style={{ marginBottom: 12 }}>
        <Input.Search allowClear placeholder={t('Search services')} onSearch={(v) => { setSearch(v); setPage(1); }} />
        <Select allowClear placeholder={t('Any state')} aria-label={t('Service state')} style={{ width: 140 }} value={state} onChange={(v) => { setState(v); setPage(1); }}
          options={choices('Running', 'Stopped', 'Failed', 'Other')} />
        <Select allowClear placeholder={t('All services')} aria-label={t('Watched filter')} style={{ width: 150 }} value={watched} onChange={(v) => { setWatched(v); setPage(1); }}
          options={labelled(WATCH_FILTERS)} />
      </Space>
      <QueryState query={query} isEmpty={(d) => d.total === 0} emptyText={t('No services match. Windows and systemd services appear after an agent reports them.')}>
        {(data) => (
          <DataTable<Service> rowKey={(r) => r.deviceId + r.name} dataSource={data.items}
            pagination={{ current: data.page, pageSize: data.pageSize, total: data.total, onChange: setPage, showSizeChanger: false }}
            columns={[
              { title: t('Watch'), dataIndex: 'isWatched', render: (v: boolean, r) => <Switch size="small" checked={v} disabled={!can('devices.write')} aria-label={t('Watch {name}', { name: r.name })}
                onChange={(checked) => action.mutate({ method: 'put', url: '/services/watch', body: { deviceId: r.deviceId, name: r.name, watched: checked } })} /> },
              { title: t('Service'), render: (_, r) => <>{r.displayName}<br /><Typography.Text type="secondary">{r.name}</Typography.Text></> },
              ...(deviceId ? [] : [{ title: t('Device'), dataIndex: 'deviceName' }]),
              { title: t('State'), dataIndex: 'state', render: (v: string) => <StatusTag value={v} /> },
              { title: t('Detail'), dataIndex: 'detail' }, { title: t('Start mode'), dataIndex: 'startMode' },
              { title: t('Availability (24h)'), align: 'right', render: (_, r) => percent(r.availability24h, 2) },
              { title: t('Last seen running'), dataIndex: 'lastRunningAt', render: (v?: string) => <Timestamp value={v} /> },
              { title: t('Collected'), dataIndex: 'collectedAt', render: (v: string) => <Timestamp value={v} /> },
            ]} />
        )}
      </QueryState>
    </>
  );
}
