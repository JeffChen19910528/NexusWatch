import { Card, Select, Typography } from 'antd';
import { useState } from 'react';
import { DataTable } from '../../components/DataTable';
import type { Range } from '../../components/HistoryChart';
import { QueryState } from '../../components/QueryState';
import { percent } from '../../lib/format';
import { msg, t } from '../../lib/i18n';
import { labelled } from '../../lib/options';
import { useData } from '../../lib/useData';

interface Availability { note: string; items: Array<{ deviceId: string; deviceName: string; dimensionKey: string; target: string; availabilityPercent: number; observations: number }> }

const SUBJECTS: Array<[string, string]> = [
  ['probe.up', msg('Endpoints')], ['service.up', msg('Services')], ['iis.site.up', msg('Websites')],
  ['iis.apppool.up', msg('App pools')], ['device.up', msg('Devices')],
];

export function AvailabilityTable({ range, deviceId }: { range: Range; deviceId?: string }) {
  const [metric, setMetric] = useState('probe.up');
  const query = useData<Availability>('/analytics/availability', { metric, deviceId, ...range }, range.range !== 'custom' || Boolean(range.from && range.to));
  return (
    <Card size="small" title={t('Availability')} extra={
      <Select aria-label={t('Availability subject')} style={{ width: 150 }} value={metric} onChange={setMetric} options={labelled(SUBJECTS)} />}>
      <QueryState query={query} isEmpty={(d) => d.items.length === 0} emptyText={t('No availability observations in this period.')}>
        {(d) => (
          <>
            <DataTable rowKey={(r) => r.deviceId + r.dimensionKey} dataSource={d.items} pagination={{ pageSize: 10 }} columns={[
              { title: t('Device'), dataIndex: 'deviceName' }, { title: t('Target'), dataIndex: 'target', render: (v: string) => v || t('Device') },
              { title: t('Availability'), dataIndex: 'availabilityPercent', align: 'right', render: (v: number) => percent(v, 3) },
              { title: t('Observations'), dataIndex: 'observations', align: 'right' },
            ]} />
            <Typography.Text type="secondary">{t(d.note)}</Typography.Text>
          </>
        )}
      </QueryState>
    </Card>
  );
}
