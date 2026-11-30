import { describe, expect, it, vi } from 'vitest';
import { withGaps } from '../components/HistoryChart';
import { resolveLayout, WIDGETS } from '../features/overview/layout';
import { ago, bitsPerSec, bytes, duration, metricValue, MISSING, percent } from './format';
import { createThrottle } from './realtime';

describe('formatting', () => {
  it('never renders a missing value as zero', () => {
    for (const value of [null, undefined, Number.NaN]) {
      expect(percent(value)).toBe(MISSING);
      expect(bytes(value)).toBe(MISSING);
      expect(duration(value)).toBe(MISSING);
      expect(metricValue(value, 'percent')).toBe(MISSING);
    }
    expect(percent(0)).toBe('0.0%');
  });

  it('formats units consistently', () => {
    expect(bytes(1536)).toBe('1.5 KiB');
    expect(bitsPerSec(10_000_000_000)).toBe('10.0 Gbit/s');
    expect(duration(90061)).toBe('1d 1h');
    expect(metricValue(0, 'boolean')).toBe('Down');
    expect(metricValue(1024, 'bytes_per_second')).toBe('1.0 KiB/s');
  });

  it('describes sample age', () => {
    const now = Date.parse('2026-06-01T12:00:00Z');
    expect(ago('2026-06-01T11:59:30Z', now)).toBe('30s ago');
    expect(ago('2026-06-01T09:00:00Z', now)).toBe('3h ago');
    expect(ago(undefined, now)).toBe('never');
  });
});

describe('chart gaps', () => {
  const point = (t: string) => ({ t, avg: 1, min: 1, max: 1 });

  it('breaks the line where data is missing', () => {
    const result = withGaps([point('2026-06-01T10:00:00Z'), point('2026-06-01T10:00:30Z'), point('2026-06-01T11:00:00Z')], 10);
    expect(result.map((r) => r[1])).toEqual([1, 1, null, 1]);
  });

  it('does not break a line for normal collection spacing', () => {
    const result = withGaps([point('2026-06-01T10:00:00Z'), point('2026-06-01T10:01:00Z')], 10);
    expect(result).toHaveLength(2);
  });
});

describe('dashboard layout', () => {
  it('keeps the saved order, ignores unknown widgets and appends new ones', () => {
    const { order, hidden } = resolveLayout({ order: ['events', 'removed-widget', 'summary'], hidden: ['top'] });
    expect(order.slice(0, 2)).toEqual(['events', 'summary']);
    expect(order).toHaveLength(Object.keys(WIDGETS).length);
    expect(hidden.has('top')).toBe(true);
  });

  it('places a newly introduced widget beside its neighbour in a saved layout', () => {
    const saved = Object.keys(WIDGETS).filter((id) => id !== 'databases');
    expect(resolveLayout({ order: saved }).order.slice(0, 3)).toEqual(['summary', 'utilization', 'databases']);
  });
});

describe('real-time throttle', () => {
  it('coalesces a burst of events into one refresh', () => {
    vi.useFakeTimers();
    const run = vi.fn();
    const throttle = createThrottle(run, 2000);
    for (let i = 0; i < 100; i++) throttle.add('/overview', '/devices');
    vi.advanceTimersByTime(2000);
    expect(run).toHaveBeenCalledTimes(1);
    expect([...(run.mock.calls[0]![0] as Set<string>)]).toEqual(['/overview', '/devices']);
    vi.useRealTimers();
  });
});
