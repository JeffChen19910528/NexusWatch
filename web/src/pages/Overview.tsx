import { SettingOutlined } from '@ant-design/icons';
import { Button, Flex, Select } from 'antd';
import { useMemo, useState } from 'react';
import type { Overview as Data } from '../api/types';
import { PageHeader } from '../components/PageHeader';
import { QueryState } from '../components/QueryState';
import { ScopeFilter } from '../features/devices/ScopeFilter';
import type { ScopeValue } from '../features/devices/ScopeFilter';
import { useDeviceOptions } from '../features/devices/useDeviceOptions';
import { CustomizeDrawer } from '../features/overview/CustomizeDrawer';
import { resolveLayout } from '../features/overview/layout';
import type { Layout, WidgetId } from '../features/overview/layout';
import { RENDERERS } from '../features/overview/registry';
import { t } from '../lib/i18n';
import { useAction, useData } from '../lib/useData';

export default function Overview() {
  const [scope, setScope] = useState<ScopeValue & { deviceId?: string }>({});
  const [customizing, setCustomizing] = useState(false);
  const query = useData<Data>('/overview', { ...scope });
  const layoutQuery = useData<Layout>('/dashboard-layout');
  const save = useAction();
  const devices = useDeviceOptions();
  const layout = useMemo(() => resolveLayout(layoutQuery.data), [layoutQuery.data]);

  const persist = (order: WidgetId[], hidden: Set<string>) =>
    save.mutate({ method: 'put', url: '/dashboard-layout', body: { order, hidden: [...hidden] } });

  return (
    <>
      <PageHeader title={t('Overview')} updatedAt={query.dataUpdatedAt} extra={
        <>
          <ScopeFilter value={scope} onChange={(v) => setScope({ ...scope, ...v })} />
          <Select allowClear showSearch optionFilterProp="label" placeholder={t('All devices')} aria-label={t('Device filter')} style={{ width: 180 }}
            value={scope.deviceId} onChange={(deviceId) => setScope({ ...scope, deviceId })} options={devices} />
          <Button icon={<SettingOutlined />} onClick={() => setCustomizing(true)}>{t('Widgets')}</Button>
        </>} />
      <QueryState query={query}>
        {(data) => (
          <Flex vertical gap={12}>
            {layout.order.filter((id) => !layout.hidden.has(id)).map((id) => <div key={id}>{RENDERERS[id]({ data, scope })}</div>)}
          </Flex>
        )}
      </QueryState>
      <CustomizeDrawer open={customizing} onClose={() => setCustomizing(false)} order={layout.order} hidden={layout.hidden} onChange={persist} />
    </>
  );
}
