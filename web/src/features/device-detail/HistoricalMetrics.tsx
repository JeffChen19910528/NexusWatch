import { Card, Flex, Select } from 'antd';
import { useState } from 'react';
import type { Latest } from '../../api/types';
import { HistoryChart, RangePicker } from '../../components/HistoryChart';
import type { Range } from '../../components/HistoryChart';
import { t } from '../../lib/i18n';
import { MetricTable } from './MetricTable';

export function HistoricalMetrics({ deviceId, rows, range, onRange }: {
  deviceId: string; rows: Latest[]; range: Range; onRange: (r: Range) => void;
}) {
  const [metric, setMetric] = useState<string>();
  const names = [...new Set(rows.map((r) => r.metric))].sort();
  return (
    <Flex vertical gap={12}>
      <Flex gap={12} wrap>
        <Select showSearch aria-label={t('Metric')} placeholder={t('Choose a metric')} style={{ width: 320 }} value={metric} onChange={setMetric}
          options={names.map((m) => ({ value: m, label: m }))} />
        <RangePicker value={range} onChange={onRange} />
      </Flex>
      {metric ? <HistoryChart title={metric} deviceId={deviceId} metric={metric} range={range} height={360} /> : null}
      <Card size="small" title={t('All latest values')}><MetricTable rows={rows} /></Card>
    </Flex>
  );
}
