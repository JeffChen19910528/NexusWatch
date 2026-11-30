import { LogoutOutlined, MenuOutlined, MoonOutlined, ReloadOutlined, SunOutlined } from '@ant-design/icons';
import { useIsFetching, useQueryClient } from '@tanstack/react-query';
import { Badge, Button, Flex, Grid, Layout, Select, Spin, Tooltip, theme } from 'antd';
import { useApp } from '../lib/appContext';
import type { Connection } from '../lib/appContext';
import { msg, t } from '../lib/i18n';
import type { Language } from '../lib/i18n';
import { LanguageSwitch } from './LanguageSwitch';
import { NotificationBell } from './NotificationBell';

const LIVE: Record<Connection, [string, 'success' | 'processing' | 'error']> = {
  connected: [msg('Live'), 'success'], reconnecting: [msg('Reconnecting'), 'processing'], disconnected: [msg('Live updates off'), 'error'],
};

export interface ShellActions {
  onSignOut: () => void; setDark: (v: boolean) => void; setRefresh: (v: number) => void; setLanguage: (language: Language) => void;
}

function RefreshControl({ setRefresh }: { setRefresh: (v: number) => void }) {
  const { refreshMs } = useApp();
  const client = useQueryClient();
  const screens = Grid.useBreakpoint();
  const options = [{ value: 0, label: t('Auto: off') }, ...[15, 30, 60].map((s) => ({ value: s * 1000, label: t('Auto: {seconds}s', { seconds: s }) }))];
  return (
    <>
      <Select aria-label={t('Automatic refresh interval')} style={{ width: screens.sm ? 130 : 90 }} value={refreshMs || 0} onChange={setRefresh} options={options} />
      <Tooltip title={t('Refresh now')}><Button aria-label={t('Refresh now')} icon={<ReloadOutlined />} onClick={() => void client.invalidateQueries()} /></Tooltip>
    </>
  );
}

export function HeaderBar({ wide, onOpenMenu, actions }: { wide: boolean; onOpenMenu: () => void; actions: ShellActions }) {
  const { me, dark, connection } = useApp();
  const screens = Grid.useBreakpoint();
  const fetching = useIsFetching();
  const { token } = theme.useToken();
  const [label, status] = LIVE[connection];
  const signOut = t('{email} ({roles}). Sign out', { email: me.email, roles: me.roles.map((r) => t(r)).join(', ') });
  return (
    // The controls wrap onto a second line on narrow screens instead of overflowing.
    <Layout.Header style={{ background: token.colorBgContainer, padding: '0 16px', borderBottom: `1px solid ${token.colorBorderSecondary}`, height: 'auto', minHeight: 64, lineHeight: 'normal' }}>
      <Flex align="center" justify="space-between" gap={8} wrap style={{ minHeight: 64, paddingBlock: 8 }}>
        <Flex align="center" gap={8}>
          {wide ? null : <Button aria-label={t('Open navigation')} icon={<MenuOutlined />} onClick={onOpenMenu} />}
          <Badge status={status} text={screens.sm ? t(label) : ''} />
          {fetching ? <Spin size="small" /> : null}
        </Flex>
        <Flex align="center" gap={8} wrap>
          <LanguageSwitch onChange={actions.setLanguage} />
          <RefreshControl setRefresh={actions.setRefresh} />
          <Button aria-label={dark ? t('Use light mode') : t('Use dark mode')} icon={dark ? <SunOutlined /> : <MoonOutlined />} onClick={() => actions.setDark(!dark)} />
          <NotificationBell />
          <Tooltip title={signOut}><Button aria-label={t('Sign out')} icon={<LogoutOutlined />} onClick={actions.onSignOut} /></Tooltip>
        </Flex>
      </Flex>
    </Layout.Header>
  );
}
