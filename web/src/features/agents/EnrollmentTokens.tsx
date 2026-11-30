import { Button, Card, Tag } from 'antd';
import { DataTable } from '../../components/DataTable';
import { QueryState } from '../../components/QueryState';
import { dateTime } from '../../lib/format';
import { t } from '../../lib/i18n';
import { useAction, useData } from '../../lib/useData';

interface Token { id: string; description: string; createdAt: string; expiresAt: string; usedAt?: string; createdBy: string }

function TokenState({ token }: { token: Token }) {
  if (token.usedAt) return <Tag color="green">{t('Used {time}', { time: dateTime(token.usedAt) })}</Tag>;
  return new Date(token.expiresAt) < new Date() ? <Tag>{t('Expired')}</Tag> : <Tag color="blue">{t('Unused')}</Tag>;
}

export function EnrollmentTokens() {
  const query = useData<Token[]>('/agents/enrollment-tokens');
  const action = useAction();
  return (
    <Card size="small" title={t('Enrollment tokens')}>
      <QueryState query={query}>
        {(data) => (
          <DataTable<Token> rowKey="id" dataSource={data} pagination={{ pageSize: 8, hideOnSinglePage: true }} columns={[
            { title: t('Description'), dataIndex: 'description' }, { title: t('Created by'), dataIndex: 'createdBy' },
            { title: t('Created'), dataIndex: 'createdAt', render: (v: string) => dateTime(v) }, { title: t('Expires'), dataIndex: 'expiresAt', render: (v: string) => dateTime(v) },
            { title: t('State'), render: (_, r) => <TokenState token={r} /> },
            { title: '', render: (_, r) => <Button size="small" danger onClick={() => action.mutate({ method: 'delete', url: `/agents/enrollment-tokens/${r.id}` })}>{t('Delete')}</Button> },
          ]} />
        )}
      </QueryState>
    </Card>
  );
}
