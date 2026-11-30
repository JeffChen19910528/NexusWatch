import { Input, Select, Space, Typography } from 'antd';
import { useState } from 'react';
import type { EventItem, Paged } from '../../api/types';
import { DataTable } from '../../components/DataTable';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { dateTime } from '../../lib/format';
import { t } from '../../lib/i18n';
import { choices } from '../../lib/options';
import { useData } from '../../lib/useData';

export function EventTable({ deviceId }: { deviceId?: string }) {
  const [page, setPage] = useState(1);
  const [level, setLevel] = useState<string>();
  const [search, setSearch] = useState('');
  const query = useData<Paged<EventItem>>('/events', { deviceId, level, search: search || undefined, page, pageSize: 25 });
  return (
    <>
      <Space wrap style={{ marginBottom: 12 }}>
        <Select allowClear placeholder={t('Any level')} aria-label={t('Event level')} style={{ width: 140 }} value={level} onChange={(v) => { setLevel(v); setPage(1); }}
          options={choices('Critical', 'Error', 'Information')} />
        <Input.Search allowClear placeholder={t('Search events')} onSearch={(v) => { setSearch(v); setPage(1); }} />
      </Space>
      <QueryState query={query}>
        {(data) => (
          <DataTable<EventItem> rowKey="id" dataSource={data.items}
            pagination={{ current: data.page, pageSize: data.pageSize, total: data.total, onChange: setPage, showSizeChanger: false }}
            columns={[
              { title: t('Time'), dataIndex: 'timestamp', render: (v: string) => dateTime(v) },
              { title: t('Level'), dataIndex: 'level', render: (v: string) => <StatusTag value={v} /> },
              ...(deviceId ? [] : [{ title: t('Device'), dataIndex: 'deviceName' }]),
              { title: t('Source'), dataIndex: 'source' },
              { title: t('Message'), dataIndex: 'message', render: (v: string) => <Typography.Paragraph ellipsis={{ rows: 2, expandable: true }} style={{ margin: 0, maxWidth: 640, whiteSpace: 'normal' }}>{v}</Typography.Paragraph> },
            ]} />
        )}
      </QueryState>
    </>
  );
}
