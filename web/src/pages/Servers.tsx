import { PlusOutlined } from '@ant-design/icons';
import { Button, Input, Popconfirm, Select, Space, Tag } from 'antd';
import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import type { Device, DeviceRow, Facets, Paged } from '../api/types';
import { DataTable } from '../components/DataTable';
import { EntityForm } from '../components/EntityForm';
import { PageHeader } from '../components/PageHeader';
import { QueryState } from '../components/QueryState';
import { StatusTag } from '../components/StatusTag';
import { Timestamp } from '../components/Timestamp';
import { DEVICE_TYPES, deviceFields } from '../features/devices/deviceFields';
import { ScopeFilter } from '../features/devices/ScopeFilter';
import type { ScopeValue } from '../features/devices/ScopeFilter';
import { useApp } from '../lib/appContext';
import { bytesPerSec, MISSING, percent } from '../lib/format';
import { t } from '../lib/i18n';
import { choices } from '../lib/options';
import { useAction, useData } from '../lib/useData';

export default function Servers() {
  const { can } = useApp();
  const [params] = useSearchParams();
  const [search, setSearch] = useState('');
  const [scope, setScope] = useState<ScopeValue>({});
  const [status, setStatus] = useState<string | undefined>(params.get('status') ?? undefined);
  const [health, setHealth] = useState<string>();
  const [type, setType] = useState<string>();
  const [tag, setTag] = useState<string>();
  const [page, setPage] = useState({ page: 1, pageSize: 25 });
  const [sort, setSort] = useState<{ sort: string; descending: boolean }>({ sort: 'name', descending: false });
  const [editing, setEditing] = useState<Device | 'new' | null>(null);
  const [groupForm, setGroupForm] = useState(false);
  const facets = useData<Facets>('/devices/facets');
  const query = useData<Paged<DeviceRow>>('/devices', { ...page, ...sort, ...scope, search: search || undefined, status, health, type, tag });
  const action = useAction();
  const reset = () => setPage((p) => ({ ...p, page: 1 }));
  const filter = (placeholder: string, value: string | undefined, set: (v?: string) => void, options: Array<{ value: string; label: string }>) => (
    <Select allowClear placeholder={placeholder} aria-label={placeholder} style={{ width: 140 }} value={value}
      onChange={(v) => { set(v); reset(); }} options={options} />
  );

  return (
    <>
      <PageHeader title={t('Servers and devices')} updatedAt={query.dataUpdatedAt} extra={can('devices.write') ? (
        <>
          <Button onClick={() => setGroupForm(true)}>{t('New group')}</Button>
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setEditing('new')}>{t('Add device')}</Button>
        </>) : null} />
      <Space wrap style={{ marginBottom: 12 }}>
        <Input.Search allowClear placeholder={t('Search name, host or IP')} style={{ width: 240 }} onSearch={(v) => { setSearch(v); reset(); }} />
        {filter(t('Status'), status, setStatus, choices('Online', 'Offline', 'Unknown'))}
        {filter(t('Health'), health, setHealth, choices('Healthy', 'Warning', 'Critical', 'Offline', 'Unknown'))}
        {filter(t('Type'), type, setType, choices(...DEVICE_TYPES))}
        {/* Tags are user data and are never translated. */}
        {filter(t('Tag'), tag, setTag, (facets.data?.tags ?? []).map((v) => ({ value: v, label: v })))}
        <ScopeFilter value={scope} onChange={(v) => { setScope(v); reset(); }} />
      </Space>
      <QueryState query={query}>
        {(data) => (
          <DataTable<DeviceRow> rowKey={(r) => r.device.id} dataSource={data.items}
            pagination={{ current: data.page, pageSize: data.pageSize, total: data.total, showSizeChanger: true, showTotal: (count) => t('{count} devices', { count }) }}
            onChange={(p, _, s) => {
              const sorter = Array.isArray(s) ? s[0] : s;
              setPage({ page: p.current ?? 1, pageSize: p.pageSize ?? 25 });
              setSort({ sort: sorter?.order ? String(sorter.columnKey) : 'name', descending: sorter?.order === 'descend' });
            }}
            columns={[
              { title: t('Name'), key: 'name', sorter: true, render: (_, r) => <Link to={`/devices/${r.device.id}`}>{r.device.name}</Link> },
              { title: t('Status'), key: 'status', sorter: true, render: (_, r) => <StatusTag value={r.device.status} /> },
              { title: t('Health'), key: 'health', sorter: true, render: (_, r) => <StatusTag value={r.device.health} /> },
              { title: 'CPU', align: 'right', render: (_, r) => percent(r.cpuPercent) },
              { title: t('Memory'), align: 'right', render: (_, r) => percent(r.memoryPercent) },
              { title: t('Fullest disk'), align: 'right', render: (_, r) => percent(r.maxDiskPercent) },
              { title: t('Network in / out'), render: (_, r) => `${bytesPerSec(r.receiveBytesPerSec)} / ${bytesPerSec(r.transmitBytesPerSec)}` },
              { title: t('Metrics sampled'), render: (_, r) => <Timestamp value={r.metricsAt} /> },
              { title: t('Environment'), key: 'environment', sorter: true, render: (_, r) => r.device.environment ?? MISSING },
              { title: t('Group / tags'), render: (_, r) => <>{r.device.groupName ? <Tag color="blue">{r.device.groupName}</Tag> : null}{r.device.tags.map((v) => <Tag key={v}>{v}</Tag>)}</> },
              { title: t('Last seen'), key: 'lastSeen', sorter: true, render: (_, r) => <Timestamp value={r.device.lastSeen} /> },
              {
                title: t('Actions'), render: (_, r) => (
                  <Space>
                    {can('devices.write') ? <Button size="small" onClick={() => setEditing(r.device)}>{t('Edit')}</Button> : null}
                    {can('agents.manage') ? (
                      <Popconfirm title={t('Delete {name}?', { name: r.device.name })} description={t('Its metric history and alerts are permanently removed.')}
                        okText={t('Delete')} okButtonProps={{ danger: true }}
                        onConfirm={() => action.mutate({ method: 'delete', url: `/devices/${r.device.id}`, success: t('Device deleted') })}>
                        <Button size="small" danger>{t('Delete')}</Button>
                      </Popconfirm>) : null}
                  </Space>),
              },
            ]} />
        )}
      </QueryState>
      <EntityForm title={editing === 'new' ? t('Add device') : t('Edit device')} open={editing !== null} onClose={() => setEditing(null)}
        fields={deviceFields(facets.data?.groups ?? [])}
        initial={editing && editing !== 'new' ? editing : { type: 'Server', enabled: true, tags: [] }}
        method={editing === 'new' ? 'post' : 'put'}
        url={editing && editing !== 'new' ? `/devices/${editing.id}` : '/devices'} success={t('Device saved')}
        transform={(v) => ({ ...v, enabled: v.enabled ?? true, tags: v.tags ?? [] })} />
      <EntityForm title={t('New device group')} open={groupForm} onClose={() => setGroupForm(false)} method="post" url="/groups" success={t('Group created')} initial={{}}
        fields={[{ name: 'name', label: t('Name'), required: true }, { name: 'description', label: t('Description') }]} />
    </>
  );
}
