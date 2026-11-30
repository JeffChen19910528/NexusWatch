import { Card, Col, Flex, Row } from 'antd';
import type { ReactNode } from 'react';
import type { Latest } from '../../api/types';
import { HistoryChart, RangePicker } from '../../components/HistoryChart';
import type { Range } from '../../components/HistoryChart';
import { msg, t } from '../../lib/i18n';
import { MetricTable } from './MetricTable';

const CHARTS: Record<'cpu' | 'memory' | 'disk' | 'network', Array<[string, string]>> = {
  cpu: [
    [msg('CPU utilisation'), 'cpu.usage_percent'], [msg('CPU frequency'), 'cpu.frequency_mhz'],
    [msg('Processes'), 'system.process_count'], [msg('Threads'), 'system.thread_count'],
  ],
  memory: [
    [msg('Memory utilisation'), 'memory.usage_percent'], [msg('Memory used'), 'memory.used_bytes'],
    [msg('Memory available'), 'memory.available_bytes'], [msg('Swap used'), 'memory.swap_used_bytes'],
  ],
  disk: [
    [msg('Disk utilisation'), 'disk.usage_percent'], [msg('Read throughput'), 'disk.read_bytes_per_sec'],
    [msg('Write throughput'), 'disk.write_bytes_per_sec'], [msg('Read IOPS'), 'disk.read_iops'], [msg('Write IOPS'), 'disk.write_iops'],
    [msg('Read latency'), 'disk.read_latency_ms'], [msg('Write latency'), 'disk.write_latency_ms'],
  ],
  network: [
    [msg('Receive throughput'), 'network.receive_bytes_per_sec'], [msg('Transmit throughput'), 'network.transmit_bytes_per_sec'],
    [msg('Receive errors (total)'), 'network.receive_errors_total'], [msg('Receive drops (total)'), 'network.receive_drops_total'],
  ],
};

/** The tab for one resource: its charts and the latest values of every series with that metric prefix. */
export function MetricGroup({ deviceId, group, rows, range, onRange, extra }: {
  deviceId: string; group: keyof typeof CHARTS; rows: Latest[]; range: Range; onRange: (r: Range) => void; extra?: ReactNode;
}) {
  return (
    <Flex vertical gap={12}>
      <RangePicker value={range} onChange={onRange} />
      {extra}
      <Row gutter={[12, 12]}>
        {CHARTS[group].map(([title, metric]) => (
          <Col key={metric} xs={24} xl={12}><HistoryChart title={t(title)} deviceId={deviceId} metric={metric} range={range} height={230} /></Col>
        ))}
      </Row>
      <Card size="small" title={t('Latest values')}><MetricTable rows={rows.filter((r) => r.metric.startsWith(`${group}.`))} /></Card>
    </Flex>
  );
}
