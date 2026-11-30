import { Alert, Card, Col, Descriptions, Flex, Row, Statistic, Typography } from 'antd';
import type { DeviceDetail, Latest } from '../../api/types';
import { Timestamp } from '../../components/Timestamp';
import { bytes, dateTime, MISSING, metricValue } from '../../lib/format';
import { msg, t } from '../../lib/i18n';
import { CollectorList } from '../collectors/CollectorList';

const TILES: Array<[string, string]> = [
  ['CPU', 'cpu.usage_percent'], [msg('Memory'), 'memory.usage_percent'],
  [msg('Uptime'), 'system.uptime_seconds'], [msg('Processes'), 'system.process_count'],
];

function Tile({ title, metric }: { title: string; metric: Latest | undefined }) {
  return (
    <Col xs={12} md={6}>
      <Card size="small">
        <Statistic title={title} valueRender={() => <>{metric ? metricValue(metric.value, metric.unit) : MISSING}</>} />
        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
          {metric ? <>{t('sampled')} <Timestamp value={metric.timestamp} /></> : t('no current sample')}
        </Typography.Text>
      </Card>
    </Col>
  );
}

function Facts({ detail, agent }: { detail: DeviceDetail; agent: DeviceDetail['agents'][number] | undefined }) {
  const { device, system } = detail;
  const rows: Array<[string, React.ReactNode]> = [
    [t('Hostname'), device.hostname], [t('IP addresses'), device.ipAddresses], [t('Operating system'), device.osDescription],
    [t('Processor'), system?.data.cpuModel], [t('Logical cores'), system?.data.logicalCores],
    [t('Nominal clock'), system?.data.cpuNominalMhz ? `${system.data.cpuNominalMhz} MHz` : undefined],
    [t('Installed memory'), system?.data.totalMemoryBytes ? bytes(system.data.totalMemoryBytes) : undefined],
    [t('Environment'), device.environment], [t('Department'), device.department], [t('Location'), device.location],
    [t('Tags'), device.tags.join(', ')], [t('Last seen'), dateTime(device.lastSeen)], [t('Inventory collected'), dateTime(system?.collectedAt)],
    [t('Agent'), agent ? `${agent.platform} ${agent.version}${agent.revokedAt ? ` (${t('revoked')})` : ''}` : t('No agent (agentless device)')],
  ];
  return (
    <Card size="small">
      <Descriptions size="small" column={{ xs: 1, md: 2 }} items={rows.map(([label, value]) => ({ key: label, label, children: value || MISSING }))} />
    </Card>
  );
}

export function DeviceOverview({ detail, rows }: { detail: DeviceDetail; rows: Latest[] }) {
  const agent = detail.agents.find((a) => !a.revokedAt) ?? detail.agents[0];
  return (
    <Flex vertical gap={12}>
      <Row gutter={[12, 12]}>
        {TILES.map(([title, name]) => <Tile key={name} title={t(title)} metric={rows.find((r) => r.metric === name && !r.stale)} />)}
      </Row>
      <Facts detail={detail} agent={agent} />
      {agent ? (
        <Card size="small" title={t('Collector status')}>
          {agent.bufferedBatches > 0 || agent.droppedBatches > 0 ? <Alert type="warning" showIcon style={{ marginBottom: 8 }}
            title={t('{buffered} batch(es) waiting to be sent, {dropped} dropped because the offline buffer was full.', { buffered: agent.bufferedBatches, dropped: agent.droppedBatches })} /> : null}
          <CollectorList collectors={agent.collectors} />
        </Card>) : null}
    </Flex>
  );
}
