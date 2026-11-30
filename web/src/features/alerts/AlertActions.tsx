import { Button, Select, Space } from 'antd';
import { useState } from 'react';
import type { Alert } from '../../api/types';
import { EntityForm } from '../../components/EntityForm';
import { useApp } from '../../lib/appContext';
import { msg, t } from '../../lib/i18n';
import { useAction } from '../../lib/useData';

const SUPPRESSIONS: Array<[number, string]> = [[60, msg('1 hour')], [480, msg('8 hours')], [1440, msg('1 day')], [10080, msg('7 days')]];

export function AlertActions({ alert }: { alert: Alert }) {
  const { can } = useApp();
  const action = useAction();
  const [acknowledging, setAcknowledging] = useState(false);
  if (!can('alerts.manage') || alert.status === 'Resolved') return null;
  return (
    <Space wrap>
      <Button size="small" type="primary" onClick={() => setAcknowledging(true)}>{t('Acknowledge')}</Button>
      <Button size="small" onClick={() => action.mutate({ method: 'post', url: `/alerts/${alert.id}/resolve`, success: t('Alert resolved') })}>{t('Resolve')}</Button>
      <Select size="small" placeholder={t('Suppress')} aria-label={t('Suppress alert')} style={{ width: 110 }} value={null}
        onChange={(minutes: number | null) => minutes && action.mutate({ method: 'post', url: `/alerts/${alert.id}/suppress`, body: { minutes }, success: t('Alert suppressed') })}
        options={SUPPRESSIONS.map(([value, label]) => ({ value, label: t(label) }))} />
      <EntityForm title={t('Acknowledge alert')} open={acknowledging} onClose={() => setAcknowledging(false)} method="post"
        url={`/alerts/${alert.id}/acknowledge`} success={t('Alert acknowledged')} initial={{}}
        fields={[{ name: 'owner', label: t('Owner'), help: t('Leave empty to take ownership yourself.') }, { name: 'note', label: t('Note'), type: 'textarea' }]} />
    </Space>
  );
}
