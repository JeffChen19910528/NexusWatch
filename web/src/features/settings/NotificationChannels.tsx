import { Button, Popconfirm, Space, Typography } from 'antd';
import { useState } from 'react';
import { DataTable } from '../../components/DataTable';
import { EntityForm } from '../../components/EntityForm';
import type { Field } from '../../components/EntityForm';
import { QueryState } from '../../components/QueryState';
import { MISSING } from '../../lib/format';
import { t } from '../../lib/i18n';
import { choices } from '../../lib/options';
import { useAction, useData } from '../../lib/useData';

interface Channel { id: string; name: string; type: string; enabled: boolean; target: string; hasSecret: boolean; minimumSeverity: string; sendRecovery: boolean; maxPerHour: number }

const yesNo = (v: boolean) => (v ? t('Yes') : t('No'));

function channelFields(): Field[] {
  return [
    { name: 'name', label: t('Name'), required: true },
    { name: 'type', label: t('Type'), type: 'select', required: true, options: choices('Email', 'Webhook', 'Dashboard') },
    { name: 'target', label: t('Recipients or URL'), visible: (v) => v.type !== 'Dashboard' },
    { name: 'secret', label: t('Webhook signing secret'), type: 'password', visible: (v) => v.type === 'Webhook', help: t('Sends an HMAC-SHA256 signature header. Leave empty to keep the stored value.') },
    { name: 'minimumSeverity', label: t('Minimum severity'), type: 'select', required: true, options: choices('Information', 'Warning', 'Critical') },
    { name: 'sendRecovery', label: t('Send recovery notifications'), type: 'switch' },
    { name: 'maxPerHour', label: t('Maximum messages per hour'), type: 'number', required: true },
    { name: 'enabled', label: t('Enabled'), type: 'switch' },
  ];
}

export function NotificationChannels() {
  const query = useData<Channel[]>('/notification-channels');
  const action = useAction();
  const [editing, setEditing] = useState<Channel | 'new' | null>(null);
  const [result, setResult] = useState<string>();
  const test = (channel: Channel) => action.mutate({ method: 'post', url: `/notification-channels/${channel.id}/test` }, {
    onSuccess: (d) => {
      const x = d as { success: boolean; error?: string };
      setResult(x.success ? t('Test sent through {name}.', { name: channel.name }) : t('Test through {name} failed: {error}', { name: channel.name, error: x.error }));
    },
  });
  return (
    <>
      <Typography.Paragraph type="secondary">{t('Email uses the SMTP settings in the server configuration. Notifications raised close together are grouped into one message.')}</Typography.Paragraph>
      <Button type="primary" style={{ marginBottom: 12 }} onClick={() => setEditing('new')}>{t('Add channel')}</Button>
      {result ? <Typography.Paragraph role="status">{result}</Typography.Paragraph> : null}
      <QueryState query={query}>
        {(data) => (
          <DataTable<Channel> rowKey="id" dataSource={data} columns={[
            { title: t('Name'), dataIndex: 'name' }, { title: t('Type'), dataIndex: 'type', render: (v: string) => t(v) },
            { title: t('Target'), dataIndex: 'target', render: (v: string) => <div style={{ maxWidth: 300, wordBreak: 'break-all' }}>{v || MISSING}</div> },
            { title: t('Minimum severity'), dataIndex: 'minimumSeverity', render: (v: string) => t(v) },
            { title: t('Recovery'), dataIndex: 'sendRecovery', render: yesNo },
            { title: t('Limit / hour'), dataIndex: 'maxPerHour' }, { title: t('Enabled'), dataIndex: 'enabled', render: yesNo },
            {
              title: t('Actions'), render: (_, r) => (
                <Space>
                  <Button size="small" onClick={() => test(r)}>{t('Test')}</Button>
                  <Button size="small" onClick={() => setEditing(r)}>{t('Edit')}</Button>
                  <Popconfirm title={t('Delete this channel?')} onConfirm={() => action.mutate({ method: 'delete', url: `/notification-channels/${r.id}` })}><Button size="small" danger>{t('Delete')}</Button></Popconfirm>
                </Space>),
            },
          ]} />
        )}
      </QueryState>
      <EntityForm title={t('Notification channel')} open={editing !== null} onClose={() => setEditing(null)}
        initial={editing && editing !== 'new' ? editing : { type: 'Email', enabled: true, minimumSeverity: 'Warning', sendRecovery: true, maxPerHour: 30 }}
        method={editing === 'new' ? 'post' : 'put'} url={editing && editing !== 'new' ? `/notification-channels/${editing.id}` : '/notification-channels'} success={t('Channel saved')}
        transform={(v) => ({ ...v, enabled: v.enabled ?? true, sendRecovery: v.sendRecovery ?? true })}
        fields={channelFields()} />
    </>
  );
}
