import { BellOutlined } from '@ant-design/icons';
import { Badge, Button, List, Popover } from 'antd';
import { Link } from 'react-router-dom';
import type { Overview } from '../api/types';
import { StatusTag } from '../components/StatusTag';
import { Timestamp } from '../components/Timestamp';
import { t } from '../lib/i18n';
import { useData } from '../lib/useData';

export function NotificationBell() {
  const { data } = useData<Overview>('/overview');
  const total = data ? data.alerts.critical + data.alerts.warning + data.alerts.information : 0;
  return (
    <Popover trigger="click" placement="bottomRight" title={t('Open alerts')} content={
      <div style={{ width: 'min(360px, 80vw)' }}>
        <List size="small" locale={{ emptyText: t('No open alerts.') }} dataSource={data?.alerts.items ?? []} renderItem={(a) => (
          <List.Item><div><StatusTag value={a.severity} /> <Link to={`/devices/${a.deviceId}`}>{a.message}</Link><br /><Timestamp value={a.triggeredAt} /></div></List.Item>
        )} />
        <Link to="/alerts">{t('Open the alert center')}</Link>
      </div>}>
      <Badge count={total} overflowCount={99} color={data?.alerts.critical ? undefined : 'gold'}>
        <Button aria-label={t('Notifications: {count} open alerts', { count: total })} icon={<BellOutlined />} />
      </Badge>
    </Popover>
  );
}
