import { Tooltip, Typography } from 'antd';
import { ago, dateTime } from '../lib/format';
import { t } from '../lib/i18n';

/** The age of a value, with the exact time on hover. */
export function Timestamp({ value }: { value: string | null | undefined }) {
  return value
    ? <Tooltip title={dateTime(value)}><Typography.Text type="secondary" style={{ whiteSpace: 'nowrap' }}>{ago(value)}</Typography.Text></Tooltip>
    : <Typography.Text type="secondary">{t('never')}</Typography.Text>;
}
