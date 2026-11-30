import { Button, Popconfirm, Space, Tag } from 'antd';
import { useState } from 'react';
import { DataTable } from '../../components/DataTable';
import { EntityForm } from '../../components/EntityForm';
import type { Field } from '../../components/EntityForm';
import { QueryState } from '../../components/QueryState';
import { useApp } from '../../lib/appContext';
import { MISSING } from '../../lib/format';
import { t } from '../../lib/i18n';
import { useAction, useData } from '../../lib/useData';
import { useDeviceOptions } from '../devices/useDeviceOptions';

interface Rule {
  id: string; name: string; metric: string; operator: string; informationThreshold?: number; warningThreshold?: number; criticalThreshold?: number;
  forSeconds: number; cooldownSeconds: number; enabled: boolean; deviceId?: string; groupId?: string; environment?: string; tag?: string; dimensionFilter?: string;
}

const OPERATORS = [['GreaterOrEqual', '>='], ['GreaterThan', '>'], ['LessThan', '<'], ['LessOrEqual', '<=']].map(([value, label]) => ({ value: value!, label: label! }));

function ruleFields(metrics: Field['options'], devices: Field['options']): Field[] {
  return [
    { name: 'name', label: t('Name'), required: true },
    { name: 'metric', label: t('Metric'), type: 'select', required: true, options: metrics },
    { name: 'operator', label: t('Condition'), type: 'select', required: true, options: OPERATORS },
    { name: 'informationThreshold', label: t('Information threshold'), type: 'number' },
    { name: 'warningThreshold', label: t('Warning threshold'), type: 'number' },
    { name: 'criticalThreshold', label: t('Critical threshold'), type: 'number', help: t('For up/down metrics use condition < with threshold 1.') },
    { name: 'forSeconds', label: t('Must hold for (seconds)'), type: 'number', required: true },
    { name: 'cooldownSeconds', label: t('Cooldown (seconds)'), type: 'number', required: true, help: t('A re-trigger inside this period reopens the alert without notifying again.') },
    { name: 'deviceId', label: t('Only this device'), type: 'select', options: devices },
    { name: 'environment', label: t('Only this environment') },
    { name: 'tag', label: t('Only devices with tag') },
    { name: 'dimensionFilter', label: t('Only series containing'), help: t('For example disk=C: or probe=intranet.') },
    { name: 'enabled', label: t('Enabled'), type: 'switch' },
  ];
}

export function AlertRules() {
  const { can } = useApp();
  const manage = can('rules.manage');
  const devices = useDeviceOptions();
  const query = useData<Rule[]>('/alert-rules');
  const metrics = useData<Array<{ name: string; unit: string }>>('/metrics/definitions');
  const action = useAction();
  const [editing, setEditing] = useState<Rule | 'new' | null>(null);
  const fields = ruleFields((metrics.data ?? []).map((m) => ({ value: m.name, label: `${m.name} (${m.unit})` })), devices);
  return (
    <>
      {manage ? <Button type="primary" style={{ marginBottom: 12 }} onClick={() => setEditing('new')}>{t('Add rule')}</Button> : null}
      <QueryState query={query}>
        {(data) => (
          <DataTable<Rule> rowKey="id" dataSource={data} columns={[
            // Built-in rule names have translations; a name an administrator typed is shown as typed.
            { title: t('Rule'), dataIndex: 'name', render: (v: string) => t(v) }, { title: t('Metric'), dataIndex: 'metric' },
            { title: t('Condition'), render: (_, r) => OPERATORS.find((o) => o.value === r.operator)?.label },
            { title: t('Info'), dataIndex: 'informationThreshold', render: (v?: number) => v ?? MISSING },
            { title: t('Warning'), dataIndex: 'warningThreshold', render: (v?: number) => v ?? MISSING },
            { title: t('Critical'), dataIndex: 'criticalThreshold', render: (v?: number) => v ?? MISSING },
            { title: t('For / cooldown'), render: (_, r) => `${r.forSeconds}s / ${r.cooldownSeconds}s` },
            { title: t('Enabled'), dataIndex: 'enabled', render: (v: boolean) => <Tag color={v ? 'green' : 'default'}>{v ? t('Enabled') : t('Disabled')}</Tag> },
            ...(manage ? [{
              title: t('Actions'), render: (_: unknown, r: Rule) => (
                <Space>
                  <Button size="small" onClick={() => setEditing(r)}>{t('Edit')}</Button>
                  <Popconfirm title={t('Delete this rule?')} description={t('Its open alerts are resolved.')} onConfirm={() => action.mutate({ method: 'delete', url: `/alert-rules/${r.id}`, success: t('Rule deleted') })}><Button size="small" danger>{t('Delete')}</Button></Popconfirm>
                </Space>),
            }] : []),
          ]} />
        )}
      </QueryState>
      <EntityForm title={t('Alert rule')} open={editing !== null} onClose={() => setEditing(null)} fields={fields}
        initial={editing && editing !== 'new' ? editing : { operator: 'GreaterOrEqual', forSeconds: 0, cooldownSeconds: 300, enabled: true }}
        method={editing === 'new' ? 'post' : 'put'} url={editing && editing !== 'new' ? `/alert-rules/${editing.id}` : '/alert-rules'} success={t('Rule saved')}
        transform={(v) => ({ ...v, enabled: v.enabled ?? true })} />
    </>
  );
}
