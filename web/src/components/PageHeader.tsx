import { Flex, Space, Typography } from 'antd';
import type { ReactNode } from 'react';
import { formatLocale, t } from '../lib/i18n';

export function PageHeader({ title, updatedAt, extra }: { title: string; updatedAt?: number; extra?: ReactNode }) {
  return (
    <Flex justify="space-between" align="center" wrap gap={12} style={{ marginBottom: 16 }}>
      <Space align="baseline" wrap>
        <Typography.Title level={3} style={{ margin: 0 }}>{title}</Typography.Title>
        {updatedAt ? <Typography.Text type="secondary">{t('loaded {time}', { time: new Date(updatedAt).toLocaleTimeString(formatLocale()) })}</Typography.Text> : null}
      </Space>
      <Space wrap>{extra}</Space>
    </Flex>
  );
}
