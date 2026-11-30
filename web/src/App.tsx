import { useQuery, useQueryClient } from '@tanstack/react-query';
import { App as AntApp, ConfigProvider, Skeleton, theme } from 'antd';
import enUS from 'antd/locale/en_US';
import zhTW from 'antd/locale/zh_TW';
import { Fragment, useCallback, useEffect, useMemo, useState } from 'react';
import { get, http, setUnauthorizedHandler } from './api/client';
import type { Me } from './api/types';
import { LiveUpdates } from './app/LiveUpdates';
import { preference, remember } from './app/preferences';
import { Shell } from './app/Shell';
import { useLanguage } from './app/useLanguage';
import { AppContext } from './lib/appContext';
import type { AppState, Connection } from './lib/appContext';
import Login from './pages/Login';

export default function App() {
  const client = useQueryClient();
  const [language, setLanguage] = useLanguage();
  const [dark, setDarkState] = useState(() => preference('nexuswatch.dark', window.matchMedia?.('(prefers-color-scheme: dark)').matches ?? false));
  const [refresh, setRefreshState] = useState(() => preference('nexuswatch.refresh', 30000));
  const [connection, setConnection] = useState<Connection>('reconnecting');
  const me = useQuery({ queryKey: ['me'], queryFn: () => get<Me>('/auth/me'), retry: false, staleTime: 60000 });

  const signedOut = useCallback(() => {
    client.removeQueries({ predicate: (q) => q.queryKey[0] !== 'me' });
    void client.resetQueries({ queryKey: ['me'] });
  }, [client]);
  useEffect(() => setUnauthorizedHandler(signedOut), [signedOut]);
  useEffect(() => { document.body.style.background = dark ? '#000' : '#f5f5f5'; document.documentElement.style.colorScheme = dark ? 'dark' : 'light'; }, [dark]);

  const state = useMemo<AppState | null>(() => me.data ? {
    me: me.data, dark, refreshMs: refresh || false, connection, can: (p) => me.data.permissions.includes(p),
  } : null, [me.data, dark, refresh, connection]);

  const actions = {
    setLanguage,
    setDark: (v: boolean) => { remember('nexuswatch.dark', v); setDarkState(v); },
    setRefresh: (v: number) => { remember('nexuswatch.refresh', v); setRefreshState(v); },
    onSignOut: () => void http.post('/auth/logout').finally(signedOut),
  };

  const content = () => {
    if (me.isPending) return <Skeleton active style={{ padding: 24 }} />;
    if (!state || me.isError) {
      return <Fragment key={language}><Login onSignedIn={() => client.resetQueries({ queryKey: ['me'] })} onLanguage={setLanguage} /></Fragment>;
    }
    return (
      <AppContext.Provider value={state}>
        {/* Outside the keyed part, so switching language does not reconnect. */}
        <LiveUpdates onConnection={setConnection} />
        <Fragment key={language}><Shell actions={actions} /></Fragment>
      </AppContext.Provider>
    );
  };

  return (
    <ConfigProvider locale={language === 'zh-TW' ? zhTW : enUS} theme={{ algorithm: dark ? theme.darkAlgorithm : theme.defaultAlgorithm, token: { borderRadius: 4 } }}>
      <AntApp>{content()}</AntApp>
    </ConfigProvider>
  );
}
