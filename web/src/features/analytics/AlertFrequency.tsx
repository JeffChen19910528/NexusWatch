import { Card, Typography } from 'antd';
import { useMemo } from 'react';
import { axisStyle, baseOption, INK, STATUS } from '../../components/chartTheme';
import EChart from '../../components/EChart';
import type { Range } from '../../components/HistoryChart';
import { QueryState } from '../../components/QueryState';
import { useApp } from '../../lib/appContext';
import { dateTime } from '../../lib/format';
import { formatLocale, t } from '../../lib/i18n';
import { useData } from '../../lib/useData';

interface Frequency { from: string; to: string; bucket: string; items: Array<{ t: string; severity: string; count: number }> }

/** Severity is a status, so it uses the reserved status colours; the legend names each one. */
const COLORS: Record<string, string> = { Critical: STATUS.critical, Warning: STATUS.warning, Information: STATUS.neutral };

function chartOption(data: Frequency, dark: boolean) {
  const times = [...new Set(data.items.map((i) => i.t))].sort();
  const counts = new Map(data.items.map((i) => [`${i.t}|${i.severity}`, i.count]));
  const axis = axisStyle(dark);
  const ink = dark ? INK.dark : INK.light;
  const label = (value: string) => data.bucket === 'hour' ? new Date(value).toLocaleString(formatLocale()) : new Date(value).toLocaleDateString(formatLocale());
  return {
    ...baseOption(dark),
    legend: { top: 0, textStyle: { color: ink.secondary } },
    xAxis: { type: 'category', data: times.map(label), ...axis },
    yAxis: { type: 'value', minInterval: 1, ...axis },
    series: Object.keys(COLORS).map((severity) => ({
      name: t(severity), type: 'bar', stack: 'alerts', barMaxWidth: 28,
      itemStyle: { color: COLORS[severity], borderColor: ink.surface, borderWidth: 1 },
      data: times.map((time) => counts.get(`${time}|${severity}`) ?? 0),
    })),
  };
}

export function AlertFrequency({ range }: { range: Range }) {
  const { dark } = useApp();
  const query = useData<Frequency>('/analytics/alert-frequency', { ...range }, range.range !== 'custom' || Boolean(range.from && range.to));
  const option = useMemo(() => (query.data ? chartOption(query.data, dark) : {}), [query.data, dark]);
  return (
    <Card size="small" title={t('Alert frequency')}>
      <QueryState query={query} isEmpty={(d) => d.items.length === 0} emptyText={t('No alerts were raised in this period.')}>
        {(d) => (
          <>
            <EChart option={option} height={240} label={t('Alerts raised per period by severity')} />
            <Typography.Text type="secondary">{t('Alerts raised per {bucket} (UTC), {from} to {to}.', { bucket: t(d.bucket), from: dateTime(d.from), to: dateTime(d.to) })}</Typography.Text>
          </>
        )}
      </QueryState>
    </Card>
  );
}
