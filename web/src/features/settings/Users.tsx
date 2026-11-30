import { Button, Tag } from 'antd';
import { useState } from 'react';
import { DataTable } from '../../components/DataTable';
import { EntityForm } from '../../components/EntityForm';
import type { Field } from '../../components/EntityForm';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { dateTime } from '../../lib/format';
import { t } from '../../lib/i18n';
import { choices } from '../../lib/options';
import { useData } from '../../lib/useData';

interface User { id: string; email: string; displayName?: string; role: string; disabled: boolean; lockedUntil?: string }

function userFields(isNew: boolean): Field[] {
  const identity: Field[] = [
    { name: 'displayName', label: t('Display name') },
    { name: 'role', label: t('Role'), type: 'select', required: true, options: choices('Administrator', 'Operator', 'Viewer') },
  ];
  return isNew
    ? [
      { name: 'email', label: t('Email'), required: true }, ...identity,
      { name: 'password', label: t('Initial password'), type: 'password', required: true, help: t('At least 12 characters with upper case, lower case and a digit.') },
    ]
    : [
      ...identity,
      { name: 'newPassword', label: t('Reset password'), type: 'password', help: t('Leave empty to keep the current password.') },
      { name: 'disabled', label: t('Disabled'), type: 'switch' },
    ];
}

export function Users() {
  const query = useData<User[]>('/users');
  const [editing, setEditing] = useState<User | 'new' | null>(null);
  const isNew = editing === 'new';
  return (
    <>
      <Button type="primary" style={{ marginBottom: 12 }} onClick={() => setEditing('new')}>{t('Add user')}</Button>
      <QueryState query={query}>
        {(data) => (
          <DataTable<User> rowKey="id" dataSource={data} columns={[
            { title: t('Email'), dataIndex: 'email' }, { title: t('Name'), dataIndex: 'displayName' },
            { title: t('Role'), dataIndex: 'role', render: (v: string) => t(v) },
            { title: t('State'), render: (_, r) => r.disabled ? <Tag color="red">{t('Disabled')}</Tag> : r.lockedUntil ? <>{t('Locked until {time}', { time: dateTime(r.lockedUntil) })}</> : <StatusTag value="Ok" /> },
            { title: '', render: (_, r) => <Button size="small" onClick={() => setEditing(r)}>{t('Edit')}</Button> },
          ]} />
        )}
      </QueryState>
      <EntityForm title={isNew ? t('Add user') : t('Edit user')} open={editing !== null} onClose={() => setEditing(null)}
        initial={editing && !isNew ? editing : { role: 'Viewer' }} method={isNew ? 'post' : 'put'}
        url={editing && editing !== 'new' ? `/users/${editing.id}` : '/users'} success={t('User saved')}
        transform={(v) => (isNew ? v : { ...v, disabled: v.disabled ?? false })}
        fields={userFields(isNew)} />
    </>
  );
}
