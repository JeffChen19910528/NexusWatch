import { Tabs } from 'antd';
import { PageHeader } from '../components/PageHeader';
import { AlertRules } from '../features/settings/AlertRules';
import { MyPassword } from '../features/settings/MyPassword';
import { NotificationChannels } from '../features/settings/NotificationChannels';
import { SystemSettings } from '../features/settings/SystemSettings';
import { Users } from '../features/settings/Users';
import { useApp } from '../lib/appContext';
import { t } from '../lib/i18n';

export default function Settings() {
  const { can } = useApp();
  return (
    <>
      <PageHeader title={t('Settings')} />
      <Tabs destroyOnHidden items={[
        { key: 'rules', label: t('Alert rules'), children: <AlertRules /> },
        ...(can('rules.manage') ? [{ key: 'channels', label: t('Notifications'), children: <NotificationChannels /> }] : []),
        { key: 'system', label: t('Retention and timing'), children: <SystemSettings /> },
        ...(can('users.manage') ? [{ key: 'users', label: t('Users and roles'), children: <Users /> }] : []),
        { key: 'account', label: t('My account'), children: <MyPassword /> },
      ]} />
    </>
  );
}
