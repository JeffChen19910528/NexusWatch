import { afterEach, describe, expect, it } from 'vitest';
import { explain } from '../features/capacity/ForecastCell';
import { duration } from './format';
import { detectLanguage, setLanguage, t } from './i18n';
import { zhTW } from './locales/zh-TW';

const sources = Object.entries(import.meta.glob<string>('../**/*.{ts,tsx}', { query: '?raw', import: 'default', eager: true }))
  .filter(([path]) => !path.includes('.test.') && !path.includes('/test/') && !path.includes('/locales/'));

/** Every literal given to t(), msg() or choices(). */
function usedKeys(): Map<string, string> {
  const keys = new Map<string, string>();
  const literal = /(?<![\w.])(?:t|msg)\(\s*(?:'((?:[^'\\]|\\.)*)'|"((?:[^"\\]|\\.)*)")/g;
  for (const [path, text] of sources) {
    for (const m of text.matchAll(literal)) keys.set(m[1] ?? m[2]!, path);
    for (const m of text.matchAll(/(?<![\w.])choices\(([^)]*)\)/g)) {
      for (const value of m[1]!.matchAll(/'([^']*)'/g)) keys.set(value[1]!, path);
    }
  }
  return keys;
}

/** Values that reach t() through a variable, mirroring the server's enumerations and built-in names. */
const DYNAMIC = [
  // device, health, severity and alert states
  'Unknown', 'Online', 'Offline', 'Healthy', 'Warning', 'Critical', 'Information', 'Triggered', 'Acknowledged', 'Resolved', 'Suppressed',
  // collector, service, probe, notification and database states
  'Ok', 'Partial', 'Unsupported', 'PermissionDenied', 'NotConfigured', 'Error', 'Running', 'Stopped', 'Failed', 'Other', 'Up', 'Down', 'Stale',
  'Pending', 'Sent', 'RateLimited', 'Escalated', 'Recovered', 'poweredOn',
  // types
  'Server', 'NetworkDevice', 'Hypervisor', 'Endpoint', 'VirtualMachine', 'Icmp', 'Tcp', 'Http', 'Dns', 'SqlServer',
  // topology, analytics and table columns
  'connected_to', 'depends_on', 'hosts', 'configured', 'collected', 'hour', 'day', 'avg', 'min', 'max',
  // built-in alert rules
  'CPU utilization', 'Memory utilization', 'Disk utilization', 'Packet loss', 'IIS website unavailable', 'IIS application pool stopped',
  'Watched service not running', 'Endpoint check failed', 'Device offline', 'SNMP device unreachable', 'Hypervisor unreachable',
  'HTTP 5xx responses per interval',
];

const placeholders = (text: string) => [...text.matchAll(/\{(\w+)\}/g)].map((m) => m[1]).sort();

describe('translations', () => {
  afterEach(() => setLanguage('en'));

  it('has Traditional Chinese for every string in the code', () => {
    const keys = usedKeys();
    expect(keys.size).toBeGreaterThan(400); // guards against the scan silently finding nothing
    expect([...keys].filter(([key]) => !(key in zhTW)).map(([key, path]) => `${path}: ${key}`)).toEqual([]);
  });

  it('has Traditional Chinese for values that are translated at run time', () => {
    expect(DYNAMIC.filter((key) => !(key in zhTW))).toEqual([]);
  });

  it('keeps the same placeholders in every translation', () => {
    const broken = Object.entries(zhTW).filter(([key, value]) => placeholders(key).join() !== placeholders(value).join());
    expect(broken.map(([key]) => key)).toEqual([]);
  });

  it('has no untranslated text written straight into the interface', () => {
    // Product names and technical abbreviations that are the same in both languages.
    const allowed = new Set(['NexusWatch', 'CPU', 'VM', 'PID', 'MAC', 'EN', 'Language / 語言']);
    const patterns = [
      /\b(?:title|placeholder|label|emptyText|aria-label|okText|description)="([A-Za-z][^"]*)"/g,
      /\b(?:title|label|success): '([A-Za-z][^']*)'/g,
      />\s*([A-Z][a-z]+(?: [A-Za-z]+)+[.:]?)\s*<\//g,
    ];
    const found = sources.filter(([path]) => path.endsWith('.tsx'))
      .flatMap(([path, text]) => patterns.flatMap((p) => [...text.matchAll(p)].map((m) => ({ path, value: m[1]! }))))
      .filter((hit) => !allowed.has(hit.value));
    expect(found.map((h) => `${h.path}: ${h.value}`)).toEqual([]);
  });

  it('switches language, fills placeholders and falls back to English', () => {
    expect(t('{count} devices', { count: 3 })).toBe('3 devices');
    setLanguage('zh-TW');
    expect(t('{count} devices', { count: 3 })).toBe('共 3 台設備');
    expect(duration(90061)).toBe('1 天 1 小時');
    expect(t('a server message without a translation')).toBe('a server message without a translation');
  });

  it('translates capacity explanations that contain figures', () => {
    setLanguage('zh-TW');
    expect(explain('Needs at least 48 hourly points spanning 3 days; has 5 points over 0.2 days.')).toBe('至少需要涵蓋 3 天的 48 筆小時資料；目前有 5 筆，涵蓋 0.2 天。');
    expect(explain('Linear extrapolation of 10.0 days of history (R² 0.91). Not a guarantee: workload changes invalidate it.')).toContain('10.0 天歷史資料');
  });

  it('follows the browser preference until the user chooses', () => {
    expect(detectLanguage(['zh-TW', 'en'])).toBe('zh-TW');
    expect(detectLanguage(['en-US', 'zh-TW'])).toBe('en');
    expect(detectLanguage([])).toBe('en');
  });
});
