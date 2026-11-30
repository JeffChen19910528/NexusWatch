import { Drawer, Grid, Layout, Menu, Skeleton, Typography, theme } from 'antd';
import { Suspense, useState } from 'react';
import { Link, Navigate, Route, Routes, useLocation } from 'react-router-dom';
import { useApp } from '../lib/appContext';
import { t } from '../lib/i18n';
import { HeaderBar } from './HeaderBar';
import type { ShellActions } from './HeaderBar';
import { DeviceDetail, NAVIGATION } from './navigation';

/** The signed-in layout: navigation, header and the routed page. */
export function Shell({ actions }: { actions: ShellActions }) {
  const { can } = useApp();
  const screens = Grid.useBreakpoint();
  const location = useLocation();
  const [menuOpen, setMenuOpen] = useState(false);
  const { token } = theme.useToken();
  const wide = Boolean(screens.lg);
  const items = NAVIGATION.filter((n) => !n.permission || can(n.permission));
  const selected = location.pathname.startsWith('/devices') ? '/servers' : location.pathname;
  const menu = (
    <Menu mode="inline" selectedKeys={[selected]} onClick={() => setMenuOpen(false)} style={{ borderInlineEnd: 0 }}
      items={items.map((n) => ({ key: n.path, icon: n.icon, label: <Link to={n.path}>{t(n.label)}</Link> }))} />
  );
  return (
    <Layout style={{ minHeight: '100vh' }}>
      {wide ? (
        <Layout.Sider width={232} theme="light" style={{ background: token.colorBgContainer, borderRight: `1px solid ${token.colorBorderSecondary}` }}>
          <Typography.Title level={4} style={{ padding: '16px 20px 8px', margin: 0 }}>NexusWatch</Typography.Title>
          <nav aria-label={t('Main')}>{menu}</nav>
        </Layout.Sider>
      ) : (
        <Drawer title="NexusWatch" placement="left" open={menuOpen} onClose={() => setMenuOpen(false)} size={260} styles={{ body: { padding: 0 } }}>{menu}</Drawer>
      )}
      <Layout style={{ minWidth: 0 }}>
        <HeaderBar wide={wide} onOpenMenu={() => setMenuOpen(true)} actions={actions} />
        <Layout.Content style={{ padding: screens.md ? 24 : 12, minWidth: 0 }}>
          <Suspense fallback={<Skeleton active />}>
            <Routes>
              {items.map((n) => <Route key={n.path} path={n.path} element={n.page} />)}
              <Route path="/devices/:id" element={<DeviceDetail />} />
              <Route path="*" element={<Navigate to="/" replace />} />
            </Routes>
          </Suspense>
        </Layout.Content>
      </Layout>
    </Layout>
  );
}
