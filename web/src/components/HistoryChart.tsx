import { Button, Card, DatePicker, Segmented, Space, Typography } from 'antd';
import type { Dayjs } from 'dayjs';
import { useMemo, useState } from 'react';
import type { HistoryResult } from '../api/types';
import { dateTime, metricValue } from '../lib/format';
import { useApp } from '../lib/appContext';
import { t } from '../lib/i18n';
import { useData } from '../lib/useData';
import { DataTable } from './DataTable';
import { QueryState } from './QueryState';
import { axisStyle, baseOption, INK, MAX_SERIES } from './chartTheme';
import EChart from './EChart';

export interface Range { range: string; from?: string; to?: string }
const PRESETS = ['1h', '6h', '24h', '7d', '30d', 'custom'];

export function RangePicker({ value, onChange }: { value: Range; onChange: (r: Range) => void }) {
  return (
    <Space wrap>
      <div style={{ maxWidth: 'calc(100vw - 48px)', overflowX: 'auto' }}>
        <Segmented aria-label={t('Time range')} options={PRESETS.map((p) => ({ value: p, label: p === 'custom' ? t('Custom') : p }))}
          value={value.range} onChange={(range) => onChange({ range: String(range) })} />
      </div>
      {value.range === 'custom' ? (
        <DatePicker.RangePicker showTime onChange={(dates) => {
          const [from, to] = (dates ?? []) as Array<Dayjs | null>;
          onChange({ range: 'custom', from: from?.toISOString(), to: to?.toISOString() });
        }} />
      ) : null}
    </Space>
  );
}

/** Splits a series wherever data is missing, so a gap is drawn as a gap instead of an interpolated line. */
export function withGaps(points: HistoryResult['series'][number]['points'], bucketSeconds: number): Array<[string, number | null]> {
  const result: Array<[string, number | null]> = [];
  // Collection intervals can exceed the bucket width, so allow a few empty buckets (and at least 2.5 minutes).
  const limit = Math.max(bucketSeconds * 3, 150) * 1000;
  let previous: number | null = null;
  for (const p of points) {
    const time = new Date(p.t).getTime();
    if (previous !== null && time - previous > limit) result.push([new Date(previous + 1000).toISOString(), null]);
    result.push([p.t, p.avg]);
    previous = time;
  }
  return result;
}

export function HistoryChart({ title, deviceId, metric, range, dimensionKey, height }: {
  title: string; deviceId: string; metric: string; range: Range; dimensionKey?: string; height?: number;
}) {
  const { dark } = useApp();
  const [table, setTable] = useState(false);
  const ready = range.range !== 'custom' || Boolean(range.from && range.to);
  const query = useData<HistoryResult>('/metrics/history', { deviceId, metric, dimensionKey, ...range }, ready);

  return (
    <Card size="small" title={title} extra={<Button type="link" size="small" onClick={() => setTable((t) => !t)}>{table ? t('Chart') : t('Table')}</Button>}>
      {!ready ? <Typography.Text type="secondary">{t('Choose a start and end time.')}</Typography.Text> : (
        <QueryState query={query} isEmpty={(d) => d.series.length === 0} emptyText={t('No samples were recorded in this period.')}>
          {(data) => <Plot data={data} dark={dark} table={table} height={height} title={title} />}
        </QueryState>
      )}
    </Card>
  );
}

function Plot({ data, dark, table, height, title }: { data: HistoryResult; dark: boolean; table: boolean; height?: number; title: string }) {
  const shown = data.series.slice(0, MAX_SERIES);
  const name = (s: HistoryResult['series'][number]) => Object.values(s.dimensions).join(' / ') || title;
  const option = useMemo(() => {
    const axis = axisStyle(dark);
    return {
      ...baseOption(dark),
      legend: shown.length > 1 ? { type: 'scroll', top: 0, textStyle: { color: (dark ? INK.dark : INK.light).secondary } } : undefined,
      xAxis: { type: 'time', min: data.from, max: data.to, ...axis, splitLine: { show: false } },
      yAxis: {
        type: 'value', ...axis, min: 0,
        max: data.unit === 'percent' ? 100 : data.unit === 'boolean' ? 1 : undefined,
        axisLabel: { ...axis.axisLabel, formatter: (v: number) => metricValue(v, data.unit) },
      },
      tooltip: { ...baseOption(dark).tooltip, valueFormatter: (v: unknown) => metricValue(typeof v === 'number' ? v : null, data.unit) },
      series: shown.map((s) => ({
        name: name(s), type: 'line', showSymbol: s.points.length < 3, symbolSize: 8, lineStyle: { width: 2 },
        connectNulls: false, data: withGaps(s.points, data.bucketSeconds),
      })),
    };
    // shown and name derive from data and title.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [data, dark, title]);

  return (
    <>
      {table ? (
        <DataTable rowKey="key" pagination={{ pageSize: 10 }}
          dataSource={data.series.flatMap((s) => s.points.map((p) => ({ key: `${s.dimensionKey}${p.t}`, series: name(s), ...p }))).reverse()}
          columns={[
            { title: t('Time'), dataIndex: 't', render: (v: string) => dateTime(v) },
            { title: t('Series'), dataIndex: 'series' },
            ...(['avg', 'min', 'max'] as const).map((k) => ({ title: t(k), dataIndex: k, render: (v: number) => metricValue(v, data.unit) })),
          ]} />
      ) : <EChart option={option} height={height} label={t('{title} chart', { title })} />}
      <Typography.Text type="secondary" style={{ fontSize: 12 }}>
        {t('Source: {source}, {seconds}s buckets (average). {from} to {to}.', { source: data.source, seconds: data.bucketSeconds, from: dateTime(data.from), to: dateTime(data.to) })}
        {data.series.length > MAX_SERIES || data.truncated ? ` ${t('Chart shows {count} series; use the table or a device filter for the rest.', { count: shown.length })}` : ''}
      </Typography.Text>
    </>
  );
}
