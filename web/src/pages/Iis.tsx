import { Alert, Card, Col, Empty, Flex, Row, Select } from 'antd';
import { useState } from 'react';
import type { Paged } from '../api/types';
import { HistoryChart, RangePicker } from '../components/HistoryChart';
import type { Range } from '../components/HistoryChart';
import { PageHeader } from '../components/PageHeader';
import { IisHosts } from '../features/iis/IisHosts';
import { IisPools } from '../features/iis/IisPools';
import { IisSites } from '../features/iis/IisSites';
import { IisStatistics } from '../features/iis/IisStatistics';
import type { Host } from '../features/iis/IisHosts';
import { ProbeTable } from '../features/network/ProbeTable';
import { msg, t } from '../lib/i18n';
import { useData } from '../lib/useData';

const CHARTS: Array<[string, string]> = [
  [msg('Website state'), 'iis.site.up'], [msg('Application pool state'), 'iis.apppool.up'],
  [msg('Application pool memory'), 'iis.apppool.working_set_bytes'], [msg('Application pool CPU'), 'iis.apppool.cpu_percent'],
  [msg('Current connections'), 'iis.site.current_connections'], [msg('Request throughput'), 'iis.site.requests_per_sec'],
  [msg('HTTP 5xx per interval'), 'iis.log.status_5xx'], [msg('HTTP 4xx per interval'), 'iis.log.status_4xx'],
];

function IisTrends({ deviceId }: { deviceId: string | undefined }) {
  const [range, setRange] = useState<Range>({ range: '24h' });
  return (
    <Card size="small" title={t('Trends')} extra={<RangePicker value={range} onChange={setRange} />}>
      {deviceId ? (
        <Row gutter={[12, 12]}>
          {CHARTS.map(([title, metric]) => <Col key={metric} xs={24} xl={12}><HistoryChart title={t(title)} metric={metric} deviceId={deviceId} range={range} height={200} /></Col>)}
        </Row>
      ) : <Empty description={t('No IIS server has reported yet.')} />}
    </Card>
  );
}

export default function Iis() {
  const [deviceId, setDeviceId] = useState<string>();
  const hosts = useData<Host[]>('/iis/hosts');
  const probes = useData<Paged<unknown>>('/network/probes', { type: 'Http', pageSize: 1 });
  const chosen = deviceId ?? hosts.data?.find((h) => h.status?.installed)?.deviceId;

  return (
    <>
      <PageHeader title={t('IIS monitoring')} updatedAt={hosts.dataUpdatedAt} extra={
        <Select allowClear placeholder={t('All IIS servers')} aria-label={t('IIS server')} style={{ width: 220 }} value={deviceId} onChange={setDeviceId}
          options={(hosts.data ?? []).map((h) => ({ value: h.deviceId, label: h.deviceName }))} />} />
      <Flex vertical gap={16}>
        <IisHosts query={hosts} deviceId={deviceId} />
        <IisSites deviceId={deviceId} />
        <IisPools deviceId={deviceId} />
        <IisStatistics deviceId={deviceId} />
        <IisTrends deviceId={chosen} />
        <Card size="small" title={t('Website availability checks (HTTP endpoints)')}>
          {probes.data?.total === 0 ? <Alert type="info" showIcon style={{ marginBottom: 8 }} title={t('Add HTTP checks to verify that websites actually respond. A started site can still be failing.')} /> : null}
          <ProbeTable />
        </Card>
      </Flex>
    </>
  );
}
