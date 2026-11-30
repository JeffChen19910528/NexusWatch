// Test fixtures only. None of these values is ever used by the application.
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render } from '@testing-library/react';
import { App as AntApp } from 'antd';
import type { ReactElement } from 'react';
import { MemoryRouter } from 'react-router-dom';
import type { AxiosAdapter, InternalAxiosRequestConfig } from 'axios';
import { http } from '../api/client';
import { AppContext } from '../lib/appContext';

export function renderWithApp(ui: ReactElement, permissions: string[] = ['monitoring.read', 'alerts.manage', 'devices.write']) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <AntApp>
        <AppContext.Provider value={{ me: { email: 't@test.local', roles: [], permissions }, dark: false, refreshMs: false, connection: 'connected', can: (p) => permissions.includes(p) }}>
          <MemoryRouter>{ui}</MemoryRouter>
        </AppContext.Provider>
      </AntApp>
    </QueryClientProvider>,
  );
}

export interface Call { method: string; url: string; body: unknown; params: unknown }

/** Replaces the HTTP transport, so requests go through the real client and its interceptors. */
export function fakeApi(routes: (call: Call) => { status?: number; data?: unknown }) {
  const calls: Call[] = [];
  const adapter: AxiosAdapter = async (config: InternalAxiosRequestConfig) => {
    const call: Call = {
      method: (config.method ?? 'get').toLowerCase(), url: config.url ?? '',
      body: typeof config.data === 'string' ? JSON.parse(config.data) : config.data, params: config.params,
    };
    calls.push(call);
    const { status = 200, data = {} } = routes(call);
    const response = { data, status, statusText: String(status), headers: {}, config };
    if (status >= 400) {
      const { AxiosError } = await import('axios');
      throw new AxiosError('failed', 'ERR_BAD_REQUEST', config, undefined, response);
    }
    return response;
  };
  http.defaults.adapter = adapter;
  return calls;
}
