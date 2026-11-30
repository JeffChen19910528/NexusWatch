import { Card, Col, Flex, Progress, Row, Space, Typography } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { STATUS } from '../components/chartTheme';
import { DataTable } from '../components/DataTable';
import { HistoryChart, RangePicker } from '../components/HistoryChart';
import type { Range } from '../components/HistoryChart';
import { PageHeader } from '../components/PageHeader';
import { QueryState } from '../components/QueryState';
import { StatusTag } from '../components/StatusTag';
import { Timestamp } from '../components/Timestamp';
import { ForecastCell } from '../features/capacity/ForecastCell';
import type { DiskForecast } from '../features/capacity/ForecastCell';
import { bytes, MISSING, percent } from '../lib/format';
import { msg, t } from '../lib/i18n';
import { useData } from '../lib/useData';

const CHARTS: Array<[string, string]> = [
  [msg('Capacity used (%)'), 'disk.usage_percent'], [msg('Capacity used'), 'disk.used_bytes'],
  [msg('Read throughput'), 'disk.read_bytes_per_sec'], [msg('Write throughput'), 'disk.write_bytes_per_sec'],
  [msg('Read IOPS'), 'disk.read_iops'], [msg('Write IOPS'), 'disk.write_iops'],
  [msg('Read latency'), 'disk.read_latency_ms'], [msg('Write latency'), 'disk.write_latency_ms'],
];

const usage = (d: DiskForecast) => d.usagePercent ?? 0;
const usageColor = (value: number) => (value >= 90 ? STATUS.critical : value >= 80 ? STATUS.warning : undefined);

function Summary({ disks }: { disks: DiskForecast[] }) {
  const critical = disks.filter((d) => usage(d) >= 90).length;
  const warning = disks.filter((d) => usage(d) >= 80 && usage(d) < 90).length;
  return (
    <Space wrap><Typography.Text>{t('{count} volumes.', { count: disks.length })}</Typography.Text>
      {critical ? <><StatusTag value="Critical" />{t('{count} at 90% or more', { count: critical })}</> : null}
      {warning ? <><StatusTag value="Warning" />{t('{count} between 80% and 90%', { count: warning })}</> : null}
      <Typography.Text type="secondary">{t('Alert thresholds are configurable under Settings.')}</Typography.Text></Space>
  );
}

export default function Disks() {
  const query = useData<DiskForecast[]>('/capacity/disks');
  const [selected, setSelected] = useState<DiskForecast | null>(null);
  const [range, setRange] = useState<Range>({ range: '7d' });
  return (
    <>
      <PageHeader title={t('Disk monitoring')} updatedAt={query.dataUpdatedAt} />
      <Flex vertical gap={16}>
        <QueryState query={query} isEmpty={(d) => d.length === 0} emptyText={t('No disk metrics have been collected.')}>
          {(data) => (
            <>
              <Summary disks={data} />
              <DataTable<DiskForecast> rowKey={(r) => r.deviceId + r.dimensionKey} dataSource={data} onRow={(r) => ({ onClick: () => setSelected(r), style: { cursor: 'pointer' } })}
                columns={[
                  { title: t('Device'), render: (_, r) => <Link to={`/devices/${r.deviceId}`}>{r.deviceName}</Link>, sorter: (a, b) => a.deviceName.localeCompare(b.deviceName) },
                  { title: t('Volume'), dataIndex: 'disk' },
                  {
                    title: t('Usage'), width: 200, sorter: (a, b) => usage(a) - usage(b),
                    render: (_, r) => <><Progress percent={usage(r)} showInfo={false} strokeColor={usageColor(usage(r))} />{percent(r.usagePercent)}</>,
                  },
                  { title: t('Used'), render: (_, r) => bytes(r.usedBytes) }, { title: t('Free'), render: (_, r) => bytes(r.totalBytes - r.usedBytes) }, { title: t('Total'), render: (_, r) => bytes(r.totalBytes) },
                  { title: t('Growth per day'), render: (_, r) => r.forecast.growthPerDay == null ? MISSING : bytes(r.forecast.growthPerDay) },
                  { title: t('Estimated time until full'), render: (_, r) => <ForecastCell forecast={r.forecast} /> },
                  { title: t('Sampled'), dataIndex: 'asOf', render: (v: string) => <Timestamp value={v} /> },
                ]} />
            </>
          )}
        </QueryState>
        {selected ? (
          <Card size="small" title={`${selected.deviceName} ${selected.disk}`} extra={<RangePicker value={range} onChange={setRange} />}>
            <Row gutter={[12, 12]}>
              {CHARTS.map(([title, metric]) => <Col key={metric} xs={24} xl={12}><HistoryChart title={t(title)} metric={metric} deviceId={selected.deviceId} dimensionKey={selected.dimensionKey} range={range} height={200} /></Col>)}
            </Row>
          </Card>
        ) : <Typography.Text type="secondary">{t("Select a volume to see its history. Physical disk health is on each device's Disk tab.")}</Typography.Text>}
      </Flex>
    </>
  );
}
