import { Space, Typography } from 'antd';
import { Link } from 'react-router-dom';
import { DataTable } from '../../components/DataTable';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { MISSING } from '../../lib/format';
import { t } from '../../lib/i18n';
import type { DatabaseEndpoint } from './types';

/** Configured checks that reach a database over the network. */
export function DatabaseEndpoints({ items }: { items: DatabaseEndpoint[] }) {
  return (
    <DataTable<DatabaseEndpoint> rowKey="probeId" dataSource={items} pagination={{ pageSize: 8, hideOnSinglePage: true }} columns={[
      { title: t('Endpoint check'), render: (_, r) => <><b>{r.engine}</b> {r.name}<br /><Typography.Text type="secondary">{r.target}{r.port ? `:${r.port}` : ''}</Typography.Text></> },
      { title: t('Device'), render: (_, r) => <Link to={`/devices/${r.deviceId}`}>{r.deviceName}</Link> },
      {
        title: t('Status'), render: (_, r) => (
          <Space size={4} wrap>
            <StatusTag value={r.state} />
            {r.stale ? <Typography.Text type="secondary">{t('result is out of date')}</Typography.Text> : null}
          </Space>),
      },
      { title: t('Response'), align: 'right', render: (_, r) => r.responseMs == null ? MISSING : `${r.responseMs.toFixed(1)} ms` },
      { title: t('Diagnostic'), dataIndex: 'message', render: (v: string | null) => <div style={{ maxWidth: 300, whiteSpace: 'normal' }}>{v ?? MISSING}</div> },
      { title: t('Checked'), dataIndex: 'checkedAt', render: (v: string | null) => <Timestamp value={v} /> },
    ]} />
  );
}
