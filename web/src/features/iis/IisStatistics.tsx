import { Card, Typography } from 'antd';
import { DataTable } from '../../components/DataTable';
import { QueryState } from '../../components/QueryState';
import { dateTime, MISSING } from '../../lib/format';
import { t } from '../../lib/i18n';
import { useData } from '../../lib/useData';

interface Statistics {
  from: string; to: string; note: string;
  sites: Array<{ deviceId: string; deviceName: string; site: string; requests?: number; status2xx?: number; status3xx?: number; status4xx?: number; status5xx?: number; averageIntervalResponseMs?: number; maxIntervalP95Ms?: number }>;
}

const milliseconds = (v?: number) => (v == null ? MISSING : `${v.toFixed(0)} ms`);

export function IisStatistics({ deviceId }: { deviceId?: string }) {
  const query = useData<Statistics>('/iis/statistics', { deviceId });
  return (
    <Card size="small" title={t('HTTP status distribution (last 24 hours, from IIS logs)')}>
      <QueryState query={query} isEmpty={(d) => d.sites.length === 0}
        emptyText={t('No IIS log data. Enable log analysis on the agent and grant it read access to the log folder.')}>
        {(data) => (
          <>
            <DataTable rowKey={(r) => r.deviceId + r.site} dataSource={data.sites} columns={[
              { title: t('Site log'), dataIndex: 'site' }, { title: t('Server'), dataIndex: 'deviceName' },
              { title: t('requests'), dataIndex: 'requests', align: 'right' },
              ...(['status2xx', 'status3xx', 'status4xx', 'status5xx'] as const).map((k) => ({ title: k.replace('status', 'HTTP '), dataIndex: k, align: 'right' as const })),
              { title: t('Avg response'), dataIndex: 'averageIntervalResponseMs', render: milliseconds },
              { title: t('Worst interval P95'), dataIndex: 'maxIntervalP95Ms', render: milliseconds },
            ]} />
            <Typography.Text type="secondary">{t(data.note)} {t('Window: {from} to {to}.', { from: dateTime(data.from), to: dateTime(data.to) })}</Typography.Text>
          </>
        )}
      </QueryState>
    </Card>
  );
}
