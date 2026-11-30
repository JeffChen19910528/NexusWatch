import { Button, Form, InputNumber } from 'antd';
import { QueryState } from '../../components/QueryState';
import { useApp } from '../../lib/appContext';
import { msg, t } from '../../lib/i18n';
import { useAction, useData } from '../../lib/useData';

const SETTING_LABELS: Record<string, string> = {
  rawRetentionDays: msg('Raw metric retention (days)'),
  fiveMinuteRetentionDays: msg('5-minute rollup retention (days)'),
  hourlyRetentionDays: msg('1-hour rollup retention (days)'),
  eventRetentionDays: msg('Device event retention (days)'),
  alertRetentionDays: msg('Resolved alert retention (days)'),
  auditRetentionDays: msg('Audit log retention (days)'),
  offlineAfterSeconds: msg('Declare an agent offline after (seconds)'),
  staleDataSeconds: msg('Treat data as stale after (seconds)'),
  heartbeatIntervalSeconds: msg('Agent heartbeat interval (seconds)'),
  notificationGroupingSeconds: msg('Notification grouping window (seconds)'),
};

export function SystemSettings() {
  const { can } = useApp();
  const query = useData<{ values: Record<string, number>; ranges: Record<string, { min: number; max: number }> }>('/settings');
  const action = useAction();
  return (
    <QueryState query={query}>
      {(data) => (
        <Form layout="vertical" style={{ maxWidth: 520 }} initialValues={data.values} disabled={!can('settings.manage')}
          onFinish={(values: Record<string, number>) => action.mutate({ method: 'put', url: '/settings', body: values, success: t('Settings saved') })}>
          {Object.entries(SETTING_LABELS).map(([key, label]) => (
            <Form.Item key={key} name={key} label={t(label)} rules={[{ required: true }]}
              extra={t('Allowed: {min} to {max}', { min: data.ranges[key]?.min, max: data.ranges[key]?.max })}>
              <InputNumber min={data.ranges[key]?.min} max={data.ranges[key]?.max} style={{ width: '100%' }} />
            </Form.Item>
          ))}
          <Button type="primary" htmlType="submit">{t('Save settings')}</Button>
        </Form>
      )}
    </QueryState>
  );
}
