import { Card, Col, Row, Typography } from 'antd';
import { Link } from 'react-router-dom';
import type { Overview, TopItem } from '../../api/types';
import { DataTable } from '../../components/DataTable';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { MISSING, percent } from '../../lib/format';
import { t } from '../../lib/i18n';

export function OpenAlerts({ data }: { data: Overview }) {
  return (
    <Card size="small" title={t('Open alerts')} extra={<Link to="/alerts">{t('Alert center')}</Link>}>
      <DataTable rowKey="id" dataSource={data.alerts.items} pagination={false} columns={[
        { title: t('Severity'), dataIndex: 'severity', render: (v: string) => <StatusTag value={v} /> },
        { title: t('Alert'), dataIndex: 'message' },
        { title: t('State'), dataIndex: 'status', render: (v: string) => <StatusTag value={v} /> },
        { title: t('Raised'), dataIndex: 'triggeredAt', render: (v: string) => <Timestamp value={v} /> },
      ]} />
    </Card>
  );
}

export function DeviceHealth({ data }: { data: Overview }) {
  return (
    <Card size="small" title={t('Device health (worst first)')}>
      <DataTable rowKey="id" dataSource={data.health} pagination={false} columns={[
        { title: t('Device'), render: (_, r) => <Link to={`/devices/${r.id}`}>{r.name}</Link> },
        { title: t('Health'), dataIndex: 'health', render: (v: string) => <StatusTag value={v} /> },
        { title: t('Status'), dataIndex: 'status', render: (v: string) => <StatusTag value={v} /> },
        { title: t('Environment'), dataIndex: 'environment', render: (v?: string) => v ?? MISSING },
        { title: t('Last seen'), dataIndex: 'lastSeen', render: (v?: string) => <Timestamp value={v} /> },
      ]} />
    </Card>
  );
}

function TopTable({ title, items }: { title: string; items: TopItem[] }) {
  return (
    <Col xs={24} lg={8}>
      <Card size="small" title={title}>
        <DataTable<TopItem> rowKey="deviceId" dataSource={items} pagination={false} columns={[
          { title: t('Device'), render: (_, r) => <Link to={`/devices/${r.deviceId}`}>{r.deviceName}{r.detail ? ` (${r.detail})` : ''}</Link> },
          { title: t('Used'), dataIndex: 'percent', align: 'right', render: (v: number) => percent(v) },
          { title: t('Sampled'), dataIndex: 'at', render: (v: string) => <Timestamp value={v} /> },
        ]} />
      </Card>
    </Col>
  );
}

export function TopConsumers({ data }: { data: Overview }) {
  return (
    <Row gutter={[12, 12]}>
      <TopTable title={t('Top CPU')} items={data.topCpu} />
      <TopTable title={t('Top memory')} items={data.topMemory} />
      <TopTable title={t('Fullest disks')} items={data.topDisk} />
    </Row>
  );
}

export function RecentEvents({ data }: { data: Overview }) {
  return (
    <Card size="small" title={t('Recent system events')}>
      <DataTable rowKey="id" dataSource={data.recentEvents} pagination={false} columns={[
        { title: t('Level'), dataIndex: 'level', render: (v: string) => <StatusTag value={v} /> },
        { title: t('Device'), dataIndex: 'deviceName' },
        { title: t('Source'), dataIndex: 'source' },
        { title: t('Message'), dataIndex: 'message', render: (v: string) => <Typography.Paragraph ellipsis={{ rows: 2, tooltip: v.slice(0, 600) }} style={{ margin: 0, maxWidth: 560, whiteSpace: 'normal' }}>{v}</Typography.Paragraph> },
        { title: t('Time'), dataIndex: 'timestamp', render: (v: string) => <Timestamp value={v} /> },
      ]} />
    </Card>
  );
}
