import { Descriptions, Drawer, Flex, Typography } from 'antd';
import { Link } from 'react-router-dom';
import type { AlertDetail } from '../../api/types';
import { DataTable } from '../../components/DataTable';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { dateTime, MISSING } from '../../lib/format';
import { t } from '../../lib/i18n';
import { useData } from '../../lib/useData';
import { AlertActions } from './AlertActions';

function Summary({ alert }: { alert: AlertDetail['alert'] }) {
  const rows: Array<[string, React.ReactNode]> = [
    [t('Device'), <Link key="d" to={`/devices/${alert.deviceId}`}>{alert.deviceName}</Link>],
    [t('Severity'), <StatusTag key="s" value={alert.severity} />], [t('Status'), <StatusTag key="t" value={alert.status} />],
    [t('Rule'), t(alert.ruleName)], [t('Metric'), alert.metric], [t('Value at trigger'), alert.triggerValue.toFixed(2)],
    [t('Latest value'), alert.lastValue.toFixed(2)], [t('Threshold'), alert.threshold], [t('Triggered'), dateTime(alert.triggeredAt)],
    [t('Last evaluated'), dateTime(alert.lastEvaluatedAt)], [t('Occurrences'), alert.occurrenceCount], [t('Owner'), alert.owner ?? MISSING],
    [t('Resolved'), alert.resolvedAt ? t('{time} by {user}', { time: dateTime(alert.resolvedAt), user: alert.resolvedBy }) : MISSING],
    [t('Suppressed until'), dateTime(alert.suppressedUntil)],
  ];
  return <Descriptions size="small" column={1} bordered items={rows.map(([label, children]) => ({ key: label, label, children }))} />;
}

export function AlertDrawer({ id, onClose }: { id: string | null; onClose: () => void }) {
  const query = useData<AlertDetail>(`/alerts/${id}`, undefined, Boolean(id));
  return (
    <Drawer title={t('Alert details')} open={Boolean(id)} onClose={onClose} size="large">
      {id ? (
        <QueryState query={query}>
          {({ alert, acknowledgments, notifications }) => (
            <Flex vertical gap={16}>
              <Typography.Text strong>{alert.message}</Typography.Text>
              <AlertActions alert={alert} />
              <Summary alert={alert} />
              <Typography.Title level={5}>{t('Acknowledgments')}</Typography.Title>
              <DataTable rowKey="at" dataSource={acknowledgments} pagination={false} columns={[
                { title: t('When'), dataIndex: 'at', render: (v: string) => dateTime(v) }, { title: t('Who'), dataIndex: 'user' }, { title: t('Note'), dataIndex: 'note' },
              ]} />
              <Typography.Title level={5}>{t('Notifications')}</Typography.Title>
              <DataTable rowKey={(r) => r.channel + r.createdAt + r.kind} dataSource={notifications} pagination={false} columns={[
                { title: t('Channel'), dataIndex: 'channel' }, { title: t('Kind'), dataIndex: 'kind', render: (v: string) => t(v) },
                { title: t('Delivery'), dataIndex: 'status', render: (v: string) => <StatusTag value={v} /> },
                { title: t('Attempts'), dataIndex: 'attempts' }, { title: t('Error'), dataIndex: 'error' },
              ]} />
            </Flex>
          )}
        </QueryState>
      ) : null}
    </Drawer>
  );
}
