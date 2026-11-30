import type { UseQueryResult } from '@tanstack/react-query';
import { Card, Flex, Space } from 'antd';
import { Link } from 'react-router-dom';
import type { Collector } from '../../api/types';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { t } from '../../lib/i18n';
import { CollectorList } from '../collectors/CollectorList';

export interface Host { deviceId: string; deviceName: string; status: { installed: boolean; serverStatus: string } | null; collectedAt?: string; collectors: Collector[] }

export function IisHosts({ query, deviceId }: { query: UseQueryResult<Host[]>; deviceId?: string }) {
  return (
    <Card size="small" title={t('Servers and collector status')}>
      <QueryState query={query} isEmpty={(d) => d.length === 0} emptyText={t('No Windows agent is enrolled.')}>
        {(data) => (
          <Flex vertical gap={12}>
            {data.filter((h) => !deviceId || h.deviceId === deviceId).map((h) => (
              <div key={h.deviceId}>
                <Space wrap>
                  <Link to={`/devices/${h.deviceId}`}><b>{h.deviceName}</b></Link>
                  <span>{t('IIS service:')}</span><StatusTag value={h.status?.serverStatus ?? 'Unknown'} /><Timestamp value={h.collectedAt} />
                </Space>
                <CollectorList collectors={h.collectors} />
              </div>
            ))}
          </Flex>
        )}
      </QueryState>
    </Card>
  );
}
