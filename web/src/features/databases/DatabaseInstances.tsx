import { Space, Switch, Typography } from 'antd';
import { Link } from 'react-router-dom';
import { DataTable } from '../../components/DataTable';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { useApp } from '../../lib/appContext';
import { t } from '../../lib/i18n';
import { useAction } from '../../lib/useData';
import type { DatabaseInstance } from './types';

/** Database engines found among the services that agents report. */
export function DatabaseInstances({ items }: { items: DatabaseInstance[] }) {
  const { can } = useApp();
  const action = useAction();
  return (
    <DataTable<DatabaseInstance> rowKey={(r) => r.deviceId + r.serviceName} dataSource={items} pagination={{ pageSize: 8, hideOnSinglePage: true }} columns={[
      { title: t('Database'), render: (_, r) => <><b>{r.engine}</b>{r.instance ? ` (${r.instance})` : ''}<br /><Typography.Text type="secondary">{r.serviceName}</Typography.Text></> },
      { title: t('Host'), render: (_, r) => <Link to={`/devices/${r.deviceId}`}>{r.deviceName}</Link> },
      {
        title: t('Status'), render: (_, r) => (
          <Space size={4} wrap>
            <StatusTag value={r.state} />
            {r.stale ? <Typography.Text type="secondary">{t('last reported {state}', { state: t(r.serviceState) })}</Typography.Text> : null}
          </Space>),
      },
      { title: t('Detail'), dataIndex: 'detail' },
      {
        title: t('Alert when down'), render: (_, r) => <Switch size="small" checked={r.watched} disabled={!can('devices.write')}
          aria-label={t('Watch {name}', { name: r.serviceName })}
          onChange={(watched) => action.mutate({ method: 'put', url: '/services/watch', body: { deviceId: r.deviceId, name: r.serviceName, watched } })} />,
      },
      { title: t('Collected'), dataIndex: 'collectedAt', render: (v: string) => <Timestamp value={v} /> },
    ]} />
  );
}
