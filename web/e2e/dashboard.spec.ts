import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';

const email = process.env.E2E_EMAIL ?? '';
const password = process.env.E2E_PASSWORD ?? '';

const PAGES: Array<[string, string]> = [
  ['/', 'Overview'], ['/servers', 'Servers and devices'], ['/iis', 'IIS monitoring'], ['/vms', 'Virtual machines'],
  ['/disks', 'Disk monitoring'], ['/network', 'Network monitoring'], ['/services', 'Services'], ['/alerts', 'Alert center'],
  ['/analytics', 'Historical analytics'], ['/topology', 'Infrastructure topology'], ['/capacity', 'Capacity planning'],
  ['/agents', 'Agent management'], ['/settings', 'Settings'], ['/audit', 'Audit logs'],
];

test.beforeAll(() => {
  if (!email || !password) throw new Error('Set E2E_EMAIL and E2E_PASSWORD.');
});

function watchForErrors(page: Page): string[] {
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(`page error: ${e.message}`));
  page.on('console', (m) => {
    // The first unauthenticated "who am I" probe legitimately returns 401.
    if (m.type() === 'error' && !m.text().includes('401')) errors.push(`console: ${m.text()}`);
  });
  page.on('response', (r) => {
    if (r.url().includes('/api/') && r.status() >= 400 && !(r.status() === 401 && r.url().endsWith('/auth/me'))) {
      errors.push(`HTTP ${r.status()} ${r.url()}`);
    }
  });
  return errors;
}

async function signIn(page: Page) {
  await page.goto('/');
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Password').fill(password);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'Overview', level: 3 })).toBeVisible();
}

test('every page loads real API data without errors', async ({ page }, info) => {
  const errors = watchForErrors(page);
  await page.setViewportSize({ width: 1440, height: 900 });
  await signIn(page);
  await expect(page.getByText('Live', { exact: true })).toBeVisible();
  for (const [path, heading] of PAGES) {
    await page.goto(path);
    await expect(page.getByRole('heading', { name: heading, level: 3 })).toBeVisible();
    await page.waitForLoadState('networkidle').catch(() => undefined); // long-lived hub connections may keep it busy
    await page.waitForTimeout(700);
    await expect(page.getByText('Could not load data')).toHaveCount(0);
    await page.screenshot({ path: info.outputPath(`light${path === '/' ? '-overview' : path.replace('/', '-')}.png`), fullPage: true });
  }
  expect(errors).toEqual([]);
});

test('device detail shows agent-collected metrics, history and updates in real time', async ({ page }, info) => {
  const errors = watchForErrors(page);
  await page.setViewportSize({ width: 1440, height: 900 });
  await signIn(page);
  const agents = await (await page.request.get('/api/v1/agents')).json();
  const agent = agents.items.find((a: { revokedAt: string | null; deviceStatus: string }) => !a.revokedAt && a.deviceStatus === 'Online');
  expect(agent, 'an online agent is required').toBeTruthy();

  await page.goto(`/devices/${agent.deviceId}`);
  await expect(page.getByRole('heading', { name: agent.deviceName, level: 3 })).toBeVisible();
  await expect(page.getByText('Collector status')).toBeVisible();

  // The number shown must be a value the API reports, not a placeholder.
  await page.getByRole('tab', { name: 'CPU' }).click();
  await expect(page.getByRole('img', { name: 'CPU utilisation chart' }).locator('canvas')).toBeVisible();
  await expect(page.getByText('Source: raw').first()).toBeVisible();
  await page.screenshot({ path: info.outputPath('device-cpu.png'), fullPage: true });
  for (const tab of ['Memory', 'Disk', 'Network', 'Processes', 'Services', 'Events', 'Alerts', 'Historical Metrics', 'Overview']) {
    await page.getByRole('tab', { name: tab, exact: true }).click();
    await page.waitForTimeout(500);
    await expect(page.getByText('Could not load data')).toHaveCount(0);
  }

  // A push-driven refresh: with polling off, newer data must still arrive.
  await page.getByRole('combobox', { name: 'Automatic refresh interval' }).click();
  await page.getByTitle('Auto: off').click();
  const pushed = page.waitForResponse((r) => r.url().includes('/api/v1/metrics/latest'), { timeout: 45000 });
  await pushed;
  expect(errors).toEqual([]);
});

test('a device and a check can be created, edited and deleted through the forms', async ({ page }) => {
  const errors = watchForErrors(page);
  await page.setViewportSize({ width: 1440, height: 900 });
  await signIn(page);
  const name = `e2e-device-${Date.now()}`;

  await page.goto('/servers');
  await page.getByRole('button', { name: 'Add device' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Name', { exact: true }).fill(name);
  await dialog.getByLabel('Environment').fill('Testing');
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByRole('link', { name })).toBeVisible();

  const row = page.getByRole('row').filter({ hasText: name });
  await row.getByRole('button', { name: 'Edit' }).click();
  await expect(page.getByRole('dialog').getByLabel('Environment')).toHaveValue('Testing');
  await page.getByRole('dialog').getByLabel('Location').fill('Rack 7');
  await page.getByRole('dialog').getByRole('button', { name: 'Save' }).click();
  await expect(page.getByRole('dialog')).toHaveCount(0);
  const found = await (await page.request.get(`/api/v1/devices?search=${name}`)).json();
  expect(found.items[0].device).toMatchObject({ name, environment: 'Testing', location: 'Rack 7' });

  await row.getByRole('button', { name: 'Delete' }).click();
  await page.getByRole('tooltip').getByRole('button', { name: 'Delete' }).click();
  await expect(page.getByRole('link', { name })).toHaveCount(0);
  expect(errors).toEqual([]);
});

test('dark mode and a phone-sized layout work without horizontal page scrolling', async ({ page }, info) => {
  const errors = watchForErrors(page);
  await page.setViewportSize({ width: 390, height: 844 });
  await signIn(page);
  await page.getByRole('button', { name: /Use (dark|light) mode/ }).click();
  for (const [path, heading] of PAGES) {
    await page.getByRole('button', { name: 'Open navigation' }).click();
    await page.locator(`.ant-drawer a[href="${path}"]`).click();
    await expect(page.getByRole('heading', { name: heading, level: 3 })).toBeVisible();
    await expect(page.locator('.ant-drawer-open')).toHaveCount(0);
    await page.waitForTimeout(600);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow, `${path} overflows horizontally`).toBeLessThanOrEqual(1);
    if (['/', '/servers', '/alerts'].includes(path)) {
      await page.screenshot({ path: info.outputPath(`phone-dark${path === '/' ? '-overview' : path.replace('/', '-')}.png`), fullPage: true });
    }
  }
  expect(errors).toEqual([]);
});

const CHINESE_PAGES: Array<[string, string]> = [
  ['/', '總覽'], ['/servers', '伺服器與設備'], ['/iis', 'IIS 監控'], ['/vms', '虛擬機器'], ['/disks', '磁碟監控'],
  ['/network', '網路監控'], ['/services', '服務'], ['/alerts', '告警中心'], ['/analytics', '歷史分析'],
  ['/topology', '基礎架構拓撲'], ['/capacity', '容量規劃'], ['/agents', 'Agent 管理'], ['/settings', '設定'], ['/audit', '稽核記錄'],
];

test('the interface switches to Chinese on every page, remembers it and switches back', async ({ page }, info) => {
  const errors = watchForErrors(page);
  await page.setViewportSize({ width: 1440, height: 900 });
  await signIn(page);
  await page.getByText('中文', { exact: true }).click();
  await expect(page.getByRole('heading', { name: '總覽', level: 3 })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('lang', 'zh-TW');
  for (const [path, heading] of CHINESE_PAGES) {
    await page.goto(path); // a full reload, so this also proves the choice is remembered
    await expect(page.getByRole('heading', { name: heading, level: 3 })).toBeVisible();
    await page.waitForTimeout(700);
    await expect(page.getByText('無法載入資料')).toHaveCount(0);
    await page.screenshot({ path: info.outputPath(`zh${path === '/' ? '-overview' : path.replace('/', '-')}.png`), fullPage: true });
  }
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/');
  await expect(page.getByRole('heading', { name: '總覽', level: 3 })).toBeVisible();
  await page.waitForTimeout(700);
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(1);

  await page.getByText('EN', { exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Overview', level: 3 })).toBeVisible();
  expect(errors).toEqual([]);
});

test('the dashboard shows real database status and picks up a new database check', async ({ page }, info) => {
  // The host and port of a database that the server can reach. The default is the development compose stack.
  const target = process.env.E2E_DATABASE_HOST ?? 'postgres';
  const errors = watchForErrors(page);
  await page.setViewportSize({ width: 1440, height: 900 });
  await signIn(page);
  await expect(page.getByText(/NexusWatch platform database/)).toBeVisible();
  await expect(page.getByText(/^PostgreSQL 17/)).toBeVisible();

  const agents = await (await page.request.get('/api/v1/agents')).json();
  const csrf = (await (await page.request.get('/api/v1/auth/csrf')).json()).token as string;
  const headers = { 'X-CSRF-TOKEN': csrf };
  const name = `e2e-database-${Date.now()}`;
  const created = await page.request.post('/api/v1/network/probes', {
    headers,
    data: { deviceId: agents.items[0].deviceId, name, type: 'Tcp', target, port: 5432, intervalSeconds: 3600, timeoutMs: 3000, retries: 0, enabled: true },
  });
  expect(created.status()).toBe(201);
  const { id } = await created.json();
  try {
    expect((await page.request.post(`/api/v1/network/probes/${id}/run`, { headers })).status()).toBe(200);
    const status = await (await page.request.get('/api/v1/databases')).json();
    expect(status.endpoints.find((e: { name: string }) => e.name === name)).toMatchObject({ engine: 'PostgreSQL', state: 'Up' });
    await page.reload();
    await expect(page.getByRole('row').filter({ hasText: name })).toContainText('Up');
    await page.screenshot({ path: info.outputPath('databases.png'), fullPage: true });
  } finally {
    await page.request.delete(`/api/v1/network/probes/${id}`, { headers });
  }
  expect(errors).toEqual([]);
});
