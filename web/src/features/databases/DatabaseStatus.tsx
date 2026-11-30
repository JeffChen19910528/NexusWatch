import { Card, Flex, Space, Typography } from 'antd';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { t } from '../../lib/i18n';
import { useData } from '../../lib/useData';
import { DatabaseEndpoints } from './DatabaseEndpoints';
import { DatabaseInstances } from './DatabaseInstances';
import { PlatformDatabaseCard } from './PlatformDatabaseCard';
import type { DatabaseOverview } from './types';

function Counts({ summary }: { summary: DatabaseOverview['summary'] }) {
  return (
    <Space size={4} wrap>
      {([['Up', summary.up], ['Down', summary.down], ['Unknown', summary.unknown]] as const)
        .filter(([, count]) => count > 0)
        .map(([state, count]) => <span key={state}><StatusTag value={state} />{count}</span>)}
    </Space>
  );
}

/** The dashboard widget. Databases appear here on their own as agents report them and checks are added. */
export function DatabaseStatus({ scope }: { scope: { environment?: string; groupId?: string; deviceId?: string } }) {
  const query = useData<DatabaseOverview>('/databases', { ...scope });
  return (
    <Card size="small" title={t('Database status')} extra={query.data ? <Counts summary={query.data.summary} /> : null}>
      <QueryState query={query}>
        {(data) => (
          <Flex vertical gap={12}>
            {data.platform ? <PlatformDatabaseCard database={data.platform} /> : null}
            {data.instances.length > 0 ? <DatabaseInstances items={data.instances} /> : null}
            {data.endpoints.length > 0 ? <DatabaseEndpoints items={data.endpoints} /> : null}
            {data.summary.total === 0 ? (
              <Typography.Text type="secondary">
                {t('No monitored database has been found. Database services appear automatically once an agent reports them; for a database without an agent, add a SQL Server or TCP check.')}
              </Typography.Text>
            ) : (
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {t('Status shows whether the service is running or the endpoint answers. It does not log in to a monitored database or run queries.')}
              </Typography.Text>
            )}
          </Flex>
        )}
      </QueryState>
    </Card>
  );
}
