import { Input, Select, Space } from 'antd';
import { useState } from 'react';
import type { Paged } from '../api/types';
import { DataTable } from '../components/DataTable';
import { PageHeader } from '../components/PageHeader';
import { QueryState } from '../components/QueryState';
import { StatusTag } from '../components/StatusTag';
import { dateTime, MISSING } from '../lib/format';
import { t } from '../lib/i18n';
import { useData } from '../lib/useData';

interface Entry { id: number; at: string; actor: string; action: string; targetType: string; targetId?: string; success: boolean; detail?: string; remoteIp?: string }

export default function AuditLogs() {
  const [page, setPage] = useState(1);
  const [actor, setActor] = useState('');
  const [action, setAction] = useState('');
  const [success, setSuccess] = useState<boolean>();
  const query = useData<Paged<Entry>>('/audit-logs', { page, pageSize: 50, actor: actor || undefined, action: action || undefined, success });
  return (
    <>
      <PageHeader title={t('Audit logs')} updatedAt={query.dataUpdatedAt} />
      <Space wrap style={{ marginBottom: 12 }}>
        <Input.Search allowClear placeholder={t('Actor')} onSearch={(v) => { setActor(v); setPage(1); }} />
        <Input.Search allowClear placeholder={t('Action')} onSearch={(v) => { setAction(v); setPage(1); }} />
        <Select allowClear placeholder={t('Any outcome')} aria-label={t('Outcome')} style={{ width: 140 }} onChange={(v: string | undefined) => { setSuccess(v === undefined ? undefined : v === 'ok'); setPage(1); }}
          options={[{ value: 'ok', label: t('Succeeded') }, { value: 'failed', label: t('Failed') }]} />
      </Space>
      <QueryState query={query}>
        {(data) => (
          <DataTable<Entry> rowKey="id" dataSource={data.items}
            pagination={{ current: data.page, pageSize: data.pageSize, total: data.total, onChange: setPage, showSizeChanger: false }}
            columns={[
              { title: t('Time'), dataIndex: 'at', render: (v: string) => dateTime(v) }, { title: t('Actor'), dataIndex: 'actor' },
              { title: t('Action'), dataIndex: 'action' }, { title: t('Outcome'), dataIndex: 'success', render: (v: boolean) => <StatusTag value={v ? 'Ok' : 'Failed'} /> },
              { title: t('Target'), render: (_, r) => `${r.targetType} ${r.targetId ?? ''}` },
              { title: t('Detail'), dataIndex: 'detail', render: (v?: string) => <div style={{ maxWidth: 420, whiteSpace: 'normal' }}>{v ?? MISSING}</div> },
              { title: t('Address'), dataIndex: 'remoteIp', render: (v?: string) => v ?? MISSING },
            ]} />
        )}
      </QueryState>
    </>
  );
}
