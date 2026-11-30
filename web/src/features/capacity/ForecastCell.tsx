import { Space, Tag, Typography } from 'antd';
import { msg, t } from '../../lib/i18n';

export interface DiskForecast {
  deviceId: string; deviceName: string; disk: string; dimensionKey: string; totalBytes: number; usedBytes: number; usagePercent: number | null; asOf: string;
  forecast: { confidence: string; growthPerDay?: number; daysUntilExhaustion?: number; rSquared?: number; spanDays: number; pointCount: number; explanation: string };
}

const CONFIDENCE: Record<string, { color: string; label: string }> = {
  InsufficientData: { color: 'default', label: msg('Insufficient data') },
  Low: { color: 'orange', label: msg('Low confidence') },
  Medium: { color: 'blue', label: msg('Medium confidence') },
  High: { color: 'green', label: msg('High confidence') },
};

/** The two explanations that contain figures. The figures are taken from the server's sentence. */
export function explain(explanation: string): string {
  const needs = /^Needs at least (\d+) hourly points spanning ([\d.]+) days; has (\d+) points over ([\d.]+) days\.$/.exec(explanation);
  if (needs) {
    return t('Needs at least {required} hourly points spanning {requiredDays} days; has {points} points over {days} days.',
      { required: needs[1], requiredDays: needs[2], points: needs[3], days: needs[4] });
  }
  const linear = /^Linear extrapolation of ([\d.]+) days of history \(R² ([\d.]+)\)\. Not a guarantee: workload changes invalidate it\.$/.exec(explanation);
  if (linear) {
    return t('Linear extrapolation of {days} days of history (R² {r2}). Not a guarantee: workload changes invalidate it.', { days: linear[1], r2: linear[2] });
  }
  return t(explanation);
}

export function ForecastCell({ forecast }: { forecast: DiskForecast['forecast'] }) {
  const confidence = CONFIDENCE[forecast.confidence];
  return (
    <div style={{ maxWidth: 360, whiteSpace: 'normal' }}>
      <Space wrap size={4}>
        <b>{forecast.daysUntilExhaustion == null ? t('No estimate') : t('about {days} days', { days: Math.floor(forecast.daysUntilExhaustion) })}</b>
        <Tag color={confidence?.color}>{t(confidence?.label ?? forecast.confidence)}</Tag>
      </Space>
      <div><Typography.Text type="secondary" style={{ fontSize: 12 }}>{explain(forecast.explanation)}</Typography.Text></div>
    </div>
  );
}
