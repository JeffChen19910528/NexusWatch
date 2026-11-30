import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import axios from 'axios';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { errorMessage, http, setUnauthorizedHandler } from '../api/client';
import { EntityForm } from '../components/EntityForm';
import type { Field } from '../components/EntityForm';
import { AlertTable } from '../features/alerts/AlertTable';
import { DatabaseStatus } from '../features/databases/DatabaseStatus';
import { setLanguage } from '../lib/i18n';
import Login from '../pages/Login';
import Overview from '../pages/Overview';
import { fakeApi, renderWithApp } from './utils';

beforeEach(() => {
  vi.spyOn(axios, 'get').mockResolvedValue({ data: { token: 'csrf-123' } });
});

const alert = {
  id: 'a1', ruleName: 'Disk utilization', deviceId: 'd1', deviceName: 'srv01', metric: 'disk.usage_percent', severity: 'Critical',
  status: 'Triggered', message: 'Disk utilization: srv01 [C:] value 96 >= 90', triggerValue: 96, lastValue: 96, threshold: 90,
  triggeredAt: '2026-06-01T10:00:00Z', lastEvaluatedAt: '2026-06-01T10:00:00Z', occurrenceCount: 1,
};

describe('API client', () => {
  it('adds the CSRF token to state-changing requests only', async () => {
    const headers: Array<string | undefined> = [];
    fakeApi(() => ({}));
    const id = http.interceptors.response.use((r) => { headers.push(r.config.headers['X-CSRF-TOKEN'] as string | undefined); return r; });
    await http.get('/devices');
    await http.post('/devices', {});
    http.interceptors.response.eject(id);
    expect(headers).toEqual([undefined, 'csrf-123']);
  });

  it('signs the user out when a session expires and explains errors', async () => {
    const expired = vi.fn();
    setUnauthorizedHandler(expired);
    fakeApi(() => ({ status: 401 }));
    await expect(http.get('/devices')).rejects.toThrow();
    expect(expired).toHaveBeenCalledOnce();
    setUnauthorizedHandler(() => {});

    fakeApi(() => ({ status: 400, data: { errors: { name: ['Name is required.'] } } }));
    const error = await http.get('/x').catch((e: unknown) => e);
    expect(errorMessage(error)).toBe('Name is required.');
  });
});

describe('login', () => {
  it('submits credentials and shows the server error on failure', async () => {
    const calls = fakeApi(() => ({ status: 401, data: { detail: 'Invalid email or password, or the account is locked.' } }));
    const signedIn = vi.fn();
    renderWithApp(<Login onSignedIn={signedIn} />);
    await userEvent.type(screen.getByLabelText('Email'), 'a@b.c');
    await userEvent.type(screen.getByLabelText('Password'), 'nope');
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByText(/Invalid email or password/)).toBeTruthy();
    expect(calls[0]).toMatchObject({ method: 'post', url: '/auth/login', body: { email: 'a@b.c', password: 'nope' } });
    expect(signedIn).not.toHaveBeenCalled();
  });
});

describe('alert interaction', () => {
  const routes = () => fakeApi((c) => (c.url === '/alerts' ? { data: { items: [alert], total: 1, page: 1, pageSize: 25 } } : {}));

  it('resolves an alert through the API', async () => {
    const calls = routes();
    renderWithApp(<AlertTable />);
    expect(await screen.findByText(alert.message)).toBeTruthy();
    await userEvent.click(screen.getByRole('button', { name: 'Resolve' }));
    await waitFor(() => expect(calls.some((c) => c.method === 'post' && c.url === '/alerts/a1/resolve')).toBe(true));
  });

  it('acknowledges with a note', async () => {
    const calls = routes();
    renderWithApp(<AlertTable />);
    await userEvent.click(await screen.findByRole('button', { name: 'Acknowledge' }));
    await userEvent.type(await screen.findByLabelText('Note'), 'on it');
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(calls.find((c) => c.url === '/alerts/a1/acknowledge')?.body).toMatchObject({ note: 'on it' }));
  });

  it('offers no actions to a viewer', async () => {
    routes();
    renderWithApp(<AlertTable />, ['monitoring.read']);
    expect(await screen.findByText(alert.message)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Resolve' })).toBeNull();
  });

  it('shows an error state with a retry action', async () => {
    fakeApi(() => ({ status: 500, data: { title: 'Server exploded' } }));
    renderWithApp(<AlertTable />);
    expect(await screen.findByText('Could not load data')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeTruthy();
  });
});

const noDatabases = { generatedAt: '2026-06-01T10:00:00Z', summary: { total: 0, up: 0, down: 0, unknown: 0 }, platform: null, instances: [], endpoints: [] };

describe('database status widget', () => {
  const found = {
    ...noDatabases,
    summary: { total: 2, up: 1, down: 0, unknown: 1 },
    platform: { engine: 'PostgreSQL', name: 'nexuswatch', version: '17.2', sizeBytes: 10485760, connections: 4, maxConnections: 100, startedAt: '2026-06-01T08:00:00Z', diagnostic: null },
    instances: [
      { deviceId: 'd1', deviceName: 'db01', engine: 'SQL Server', instance: 'SQLEXPRESS', serviceName: 'MSSQL$SQLEXPRESS', displayName: 'SQL', state: 'Up', serviceState: 'Running', detail: null, stale: false, watched: false, collectedAt: '2026-06-01T10:00:00Z', lastRunningAt: null },
      { deviceId: 'd2', deviceName: 'db02', engine: 'PostgreSQL', instance: '17', serviceName: 'postgresql-x64-17', displayName: 'PG', state: 'Unknown', serviceState: 'Running', detail: null, stale: true, watched: true, collectedAt: '2026-06-01T09:00:00Z', lastRunningAt: null },
    ],
  };

  it('lists what was found, marks stale data and lets a user turn on alerting', async () => {
    const calls = fakeApi((c) => (c.url === '/databases' ? { data: found } : {}));
    renderWithApp(<DatabaseStatus scope={{}} />);
    expect(await screen.findByText('SQL Server')).toBeTruthy();
    expect(screen.getByText('PostgreSQL 17.2')).toBeTruthy();
    expect(screen.getByText('4 of 100 allowed')).toBeTruthy();
    expect(screen.getByText('last reported Running')).toBeTruthy();
    await userEvent.click(screen.getByRole('switch', { name: 'Watch MSSQL$SQLEXPRESS' }));
    await waitFor(() => expect(calls.find((c) => c.url === '/services/watch')?.body)
      .toEqual({ deviceId: 'd1', name: 'MSSQL$SQLEXPRESS', watched: true }));
  });

  it('says how databases get listed when none has been found', async () => {
    fakeApi(() => ({ data: noDatabases }));
    renderWithApp(<DatabaseStatus scope={{}} />);
    expect(await screen.findByText(/No monitored database has been found/)).toBeTruthy();
    expect(screen.queryByRole('table')).toBeNull();
  });

  it('is shown in Chinese when that language is chosen', async () => {
    setLanguage('zh-TW');
    try {
      fakeApi(() => ({ data: found }));
      renderWithApp(<DatabaseStatus scope={{}} />);
      expect(await screen.findByText('資料庫狀態')).toBeTruthy();
      expect(await screen.findByText('最後回報：執行中')).toBeTruthy();
      expect(screen.getByText('4／上限 100')).toBeTruthy();
    } finally {
      setLanguage('en');
    }
  });
});

describe('language switch', () => {
  it('reports the language the user picks on the sign-in page', async () => {
    const chosen = vi.fn();
    renderWithApp(<Login onSignedIn={() => {}} onLanguage={chosen} />);
    await userEvent.click(screen.getByText('中文'));
    expect(chosen).toHaveBeenCalledWith('zh-TW');
  });
});

describe('overview dashboard', () => {
  const empty = {
    generatedAt: '2026-06-01T10:00:00Z', devices: { total: 3, online: 2, offline: 1, unknown: 0 },
    alerts: { critical: 1, warning: 0, information: 0, items: [] }, cpuPercent: null,
    memoryPercent: { value: 42.5, devices: 2, oldestSampleAt: '2026-06-01T09:59:00Z', newestSampleAt: '2026-06-01T10:00:00Z' },
    storagePercent: null, receiveBytesPerSec: null, transmitBytesPerSec: null, iis: null, virtualization: null,
    topCpu: [], topMemory: [], topDisk: [], recentEvents: [], health: [],
  };

  it('shows collected values and states clearly where there is no data', async () => {
    fakeApi((c) => {
      if (c.url === '/overview') return { data: empty };
      if (c.url === '/databases') return { data: noDatabases };
      if (c.url === '/devices/facets') return { data: { environments: [], tags: [], groups: [] } };
      if (c.url === '/devices') return { data: { items: [], total: 0, page: 1, pageSize: 200 } };
      return { data: {} };
    });
    renderWithApp(<Overview />);
    expect(await screen.findByText('42.5%')).toBeTruthy();
    expect(screen.getByText('Registered devices')).toBeTruthy();
    expect(screen.getAllByText('No current data from any device.').length).toBe(2);
    expect(screen.getByText('no site data collected')).toBeTruthy();
    expect(screen.getByText('no hypervisor data')).toBeTruthy();
    expect(screen.queryByText('0.0%')).toBeNull();
  });
});

describe('entity form', () => {
  const fields: Field[] = [
    { name: 'name', label: 'Name', required: true },
    { name: 'port', label: 'Port', type: 'number' },
    { name: 'enabled', label: 'Enabled', type: 'switch' },
    { name: 'secret', label: 'Secret', type: 'password' },
    { name: 'description', label: 'Description', type: 'textarea' },
  ];

  it('submits what the user typed, shows initial values and fills URL placeholders', async () => {
    const calls = fakeApi(() => ({}));
    renderWithApp(<EntityForm title="Edit" open onClose={() => {}} fields={fields} method="put" url="/things/{name}" success="ok"
      initial={{ name: 'old', port: 161, enabled: false, description: 'keep me' }} />);
    const name = await screen.findByLabelText('Name');
    expect((name as HTMLInputElement).value).toBe('old');
    await userEvent.clear(name);
    await userEvent.type(name, 'new name');
    await userEvent.clear(screen.getByLabelText('Port'));
    await userEvent.type(screen.getByLabelText('Port'), '1161');
    await userEvent.click(screen.getByRole('switch'));
    await userEvent.type(screen.getByLabelText('Secret'), 'hunter2');
    await userEvent.clear(screen.getByLabelText('Description'));
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(calls.at(-1)).toMatchObject({
      method: 'put', url: '/things/new%20name',
      body: { name: 'new name', port: 1161, enabled: true, secret: 'hunter2', description: null },
    }));
  });

  it('does not submit while a required field is empty', async () => {
    const calls = fakeApi(() => ({}));
    renderWithApp(<EntityForm title="Add" open onClose={() => {}} fields={fields} method="post" url="/things" success="ok" initial={{}} />);
    await userEvent.click(await screen.findByRole('button', { name: 'Save' }));
    expect(await screen.findByText('Name is required.')).toBeTruthy();
    expect(calls).toHaveLength(0);
  });
});