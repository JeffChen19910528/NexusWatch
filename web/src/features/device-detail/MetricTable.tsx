import type { Latest } from '../../api/types';
import { DataTable } from '../../components/DataTable';
import { StatusTag } from '../../components/StatusTag';
import { dateTime, MISSING, metricValue } from '../../lib/format';
import { t } from '../../lib/i18n';

export function MetricTable({ rows }: { rows: Latest[] }) {
  return (
    <DataTable<Latest> rowKey={(r) => `${r.metric}|${r.dimensionKey}`} dataSource={rows} pagination={{ pageSize: 20, hideOnSinglePage: true }} columns={[
      { title: t('Metric'), dataIndex: 'metric', sorter: (a, b) => a.metric.localeCompare(b.metric) },
      { title: t('Target'), render: (_, r) => Object.values(r.dimensions).join(' / ') || MISSING },
      { title: t('Value'), align: 'right', render: (_, r) => metricValue(r.value, r.unit) },
      { title: t('Collected at'), dataIndex: 'timestamp', render: (v: string, r) => <>{dateTime(v)} {r.stale ? <StatusTag value="Stale" /> : null}</> },
    ]} />
  );
}
