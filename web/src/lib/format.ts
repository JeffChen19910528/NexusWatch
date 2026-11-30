import { formatLocale, t } from './i18n';

/** Every formatter shows "—" for a missing value; absence must never look like zero. */
export const MISSING = '—';

const present = (v: number | null | undefined): v is number => typeof v === 'number' && Number.isFinite(v);

export function percent(v: number | null | undefined, digits = 1): string {
  return present(v) ? `${v.toFixed(digits)}%` : MISSING;
}

export function bytes(v: number | null | undefined): string {
  if (!present(v)) return MISSING;
  const units = ['B', 'KiB', 'MiB', 'GiB', 'TiB', 'PiB'];
  let value = Math.abs(v);
  let i = 0;
  while (value >= 1024 && i < units.length - 1) { value /= 1024; i++; }
  return `${v < 0 ? '-' : ''}${value.toFixed(i === 0 ? 0 : 1)} ${units[i]}`;
}

export function bytesPerSec(v: number | null | undefined): string {
  return present(v) ? `${bytes(v)}/s` : MISSING;
}

export function bitsPerSec(v: number | null | undefined): string {
  if (!present(v)) return MISSING;
  const units = ['bit/s', 'kbit/s', 'Mbit/s', 'Gbit/s', 'Tbit/s'];
  let value = v;
  let i = 0;
  while (value >= 1000 && i < units.length - 1) { value /= 1000; i++; }
  return `${value.toFixed(i === 0 ? 0 : 1)} ${units[i]}`;
}

export function duration(seconds: number | null | undefined): string {
  if (!present(seconds)) return MISSING;
  const d = Math.floor(seconds / 86400);
  const h = Math.floor((seconds % 86400) / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  if (d > 0) return t('{d}d {h}h', { d, h });
  if (h > 0) return t('{h}h {m}m', { h, m });
  return m > 0 ? t('{m}m', { m }) : t('{s}s', { s: Math.floor(seconds) });
}

export function metricValue(v: number | null | undefined, unit: string): string {
  if (!present(v)) return MISSING;
  switch (unit) {
    case 'percent': return percent(v);
    case 'bytes': return bytes(v);
    case 'bytes_per_second': return bytesPerSec(v);
    case 'bits_per_second': return bitsPerSec(v);
    case 'milliseconds': return `${v.toFixed(v < 10 ? 2 : 0)} ms`;
    case 'seconds': return duration(v);
    case 'megahertz': return `${v.toFixed(0)} MHz`;
    case 'boolean': return v >= 1 ? t('Up') : t('Down');
    case 'per_second': return `${v.toFixed(1)}/s`;
    default: return Number.isInteger(v) ? v.toLocaleString(formatLocale()) : v.toFixed(2);
  }
}

export function dateTime(iso: string | null | undefined): string {
  return iso ? new Date(iso).toLocaleString(formatLocale()) : MISSING;
}

export function ago(iso: string | null | undefined, now = Date.now()): string {
  if (!iso) return t('never');
  const seconds = Math.max(0, Math.round((now - new Date(iso).getTime()) / 1000));
  if (seconds < 60) return t('{n}s ago', { n: seconds });
  if (seconds < 3600) return t('{n}m ago', { n: Math.floor(seconds / 60) });
  if (seconds < 86400) return t('{n}h ago', { n: Math.floor(seconds / 3600) });
  return t('{n}d ago', { n: Math.floor(seconds / 86400) });
}
