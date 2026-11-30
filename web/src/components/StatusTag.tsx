import {
  CheckCircleFilled, CloseCircleFilled, ExclamationCircleFilled, InfoCircleFilled, MinusCircleOutlined, QuestionCircleOutlined, StopOutlined,
} from '@ant-design/icons';
import { Tag } from 'antd';
import type { ReactNode } from 'react';
import { t } from '../lib/i18n';

type Tone = 'success' | 'warning' | 'error' | 'processing' | 'default';

const STYLES: Array<{ color: Tone; icon: ReactNode; values: string[] }> = [
  { color: 'success', icon: <CheckCircleFilled />, values: ['Online', 'Healthy', 'Running', 'Started', 'Up', 'Ok', 'Sent', 'Resolved', 'poweredOn'] },
  { color: 'warning', icon: <ExclamationCircleFilled />, values: ['Warning', 'Partial'] },
  { color: 'warning', icon: <StopOutlined />, values: ['PermissionDenied'] },
  { color: 'processing', icon: <InfoCircleFilled />, values: ['Pending', 'Information', 'Acknowledged'] },
  { color: 'error', icon: <CloseCircleFilled />, values: ['Offline', 'Critical', 'Down', 'Failed', 'Error'] },
  { color: 'error', icon: <ExclamationCircleFilled />, values: ['Triggered'] },
  { color: 'default', icon: <MinusCircleOutlined />, values: ['Stopped'] },
];

/** State is always conveyed by icon and text, never by colour alone. */
export function StatusTag({ value }: { value: string | null | undefined }) {
  const text = value ?? 'Unknown';
  const style = STYLES.find((s) => s.values.includes(text));
  return <Tag color={style?.color ?? 'default'} icon={style?.icon ?? <QuestionCircleOutlined />}>{t(text)}</Tag>;
}
