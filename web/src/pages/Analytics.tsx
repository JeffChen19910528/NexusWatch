import { Col, Flex, Row, Select, Space, Typography } from 'antd';
import { useState } from 'react';
import { HistoryChart, RangePicker } from '../components/HistoryChart';
import type { Range } from '../components/HistoryChart';
import { PageHeader } from '../components/PageHeader';
import { AlertFrequency } from '../features/analytics/AlertFrequency';
import { AvailabilityTable } from '../features/analytics/AvailabilityTable';
import { useDeviceOptions } from '../features/devices/useDeviceOptions';
import { msg, t } from '../lib/i18n';

const CHARTS: Array<[string, string]> = [
  [msg('CPU trend'), 'cpu.usage_percent'], [msg('Memory trend'), 'memory.usage_percent'], [msg('Disk utilisation'), 'disk.usage_percent'],
  [msg('Network receive'), 'network.receive_bytes_per_sec'], [msg('Network transmit'), 'network.transmit_bytes_per_sec'],
  [msg('IIS request throughput'), 'iis.site.requests_per_sec'], [msg('IIS requests (logs)'), 'iis.log.requests'],
  [msg('VM CPU utilisation'), 'vm.cpu_usage_percent'], [msg('Service availability'), 'service.up'], [msg('Endpoint availability'), 'probe.up'],
];

export default function Analytics() {
  const devices = useDeviceOptions();
  const [device, setDevice] = useState<string>();
  const [range, setRange] = useState<Range>({ range: '24h' });
  const [metrics, setMetrics] = useState<string[]>(['cpu.usage_percent', 'memory.usage_percent']);
  const selected = device ?? devices[0]?.value;
  const titleOf = (metric: string) => t(CHARTS.find((c) => c[1] === metric)?.[0] ?? metric);
  return (
    <>
      <PageHeader title={t('Historical analytics')} extra={<RangePicker value={range} onChange={setRange} />} />
      <Flex vertical gap={16}>
        <Space wrap>
          <Select showSearch optionFilterProp="label" aria-label={t('Analytics device')} placeholder={t('Device')} style={{ width: 240 }} options={devices} value={selected} onChange={setDevice} />
          <Select mode="multiple" aria-label={t('Charts')} placeholder={t('Charts')} style={{ minWidth: 'min(320px, 100%)', maxWidth: 720 }} value={metrics} onChange={setMetrics}
            options={CHARTS.map(([label, value]) => ({ label: t(label), value }))} />
        </Space>
        {selected ? (
          <Row gutter={[12, 12]}>
            {metrics.map((m) => <Col key={m} xs={24} xl={12}><HistoryChart title={titleOf(m)} metric={m} deviceId={selected} range={range} height={240} /></Col>)}
          </Row>
        ) : <Typography.Text type="secondary">{t('Add a device to explore its history.')}</Typography.Text>}
        <AlertFrequency range={range} />
        <AvailabilityTable range={range} />
      </Flex>
    </>
  );
}
