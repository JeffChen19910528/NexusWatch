import { Card, Tabs } from 'antd';
import { useEffect, useState } from 'react';
import { useParams } from 'react-router-dom';
import type { DeviceDetail as Detail, Latest } from '../api/types';
import type { Range } from '../components/HistoryChart';
import { PageHeader } from '../components/PageHeader';
import { QueryState } from '../components/QueryState';
import { StatusTag } from '../components/StatusTag';
import { AlertTable } from '../features/alerts/AlertTable';
import { DeviceDisks } from '../features/device-detail/DeviceDisks';
import { DeviceOverview } from '../features/device-detail/DeviceOverview';
import { DeviceProcesses } from '../features/device-detail/DeviceProcesses';
import { HistoricalMetrics } from '../features/device-detail/HistoricalMetrics';
import { MetricGroup } from '../features/device-detail/MetricGroup';
import { EventTable } from '../features/events/EventTable';
import { InterfaceTable } from '../features/network/InterfaceTable';
import { ServiceTable } from '../features/services/ServiceTable';
import { t } from '../lib/i18n';
import { watchDevice } from '../lib/realtime';
import { useData } from '../lib/useData';

export default function DeviceDetail() {
  const { id = '' } = useParams();
  const [range, setRange] = useState<Range>({ range: '1h' });
  const detail = useData<Detail>(`/devices/${id}`);
  const latest = useData<Latest[]>('/metrics/latest', { deviceId: id });
  useEffect(() => watchDevice(id), [id]);
  const rows = latest.data ?? [];

  const group = (key: 'cpu' | 'memory' | 'disk' | 'network', extra?: React.ReactNode) => (
    <MetricGroup deviceId={id} group={key} rows={rows} range={range} onRange={setRange} extra={extra} />
  );

  return (
    <QueryState query={detail}>
      {(d) => (
        <>
          <PageHeader title={d.device.name} updatedAt={detail.dataUpdatedAt} extra={<><StatusTag value={d.device.status} /><StatusTag value={d.device.health} /></>} />
          <Tabs destroyOnHidden items={[
            { key: 'overview', label: t('Overview'), children: <DeviceOverview detail={d} rows={rows} /> },
            { key: 'cpu', label: 'CPU', children: group('cpu') },
            { key: 'memory', label: t('Memory'), children: group('memory') },
            { key: 'disk', label: t('Disk'), children: group('disk', <DeviceDisks disks={d.disks} />) },
            { key: 'network', label: t('Network'), children: group('network', <Card size="small" title={t('Interfaces')}><InterfaceTable deviceId={id} /></Card>) },
            { key: 'processes', label: t('Processes'), children: <DeviceProcesses deviceId={id} /> },
            { key: 'services', label: t('Services'), children: <ServiceTable deviceId={id} /> },
            { key: 'events', label: t('Events'), children: <EventTable deviceId={id} /> },
            { key: 'alerts', label: t('Alerts'), children: <AlertTable deviceId={id} /> },
            { key: 'history', label: t('Historical Metrics'), children: <HistoricalMetrics deviceId={id} rows={rows} range={range} onRange={setRange} /> },
          ]} />
        </>
      )}
    </QueryState>
  );
}
