import { ArrowDownOutlined, ArrowUpOutlined } from '@ant-design/icons';
import { Card, Col, Progress, Row, Statistic, Typography } from 'antd';
import type { Aggregate, Overview } from '../../api/types';
import { STATUS } from '../../components/chartTheme';
import { Timestamp } from '../../components/Timestamp';
import { bytesPerSec, MISSING, percent } from '../../lib/format';
import { t } from '../../lib/i18n';

function Usage({ title, data }: { title: string; data: Aggregate | null }) {
  const color = data && data.value >= 95 ? STATUS.critical : data && data.value >= 80 ? STATUS.warning : undefined;
  return (
    <Col xs={24} sm={12} xl={6}>
      <Card size="small" style={{ height: '100%' }}>
        <Statistic title={title} valueRender={() => <>{data ? percent(data.value) : MISSING}</>} />
        {data ? <Progress percent={Math.min(100, data.value)} showInfo={false} strokeColor={color} /> : null}
        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
          {data
            ? <>{t('From {count} device(s), oldest sample', { count: data.devices })} <Timestamp value={data.oldestSampleAt} /></>
            : t('No current data from any device.')}
        </Typography.Text>
      </Card>
    </Col>
  );
}

export function Utilisation({ data }: { data: Overview }) {
  return (
    <Row gutter={[12, 12]}>
      <Usage title={t('CPU (core-weighted)')} data={data.cpuPercent} />
      <Usage title={t('Memory')} data={data.memoryPercent} />
      <Usage title={t('Storage')} data={data.storagePercent} />
      <Col xs={24} sm={12} xl={6}>
        <Card size="small" style={{ height: '100%' }}>
          <Typography.Text type="secondary">{t('Network throughput (all interfaces)')}</Typography.Text>
          <Typography.Title level={4} style={{ margin: '6px 0' }}>
            <ArrowDownOutlined aria-label={t('receive')} /> {bytesPerSec(data.receiveBytesPerSec?.value)}<br />
            <ArrowUpOutlined aria-label={t('transmit')} /> {bytesPerSec(data.transmitBytesPerSec?.value)}
          </Typography.Title>
          {data.receiveBytesPerSec ? <Typography.Text type="secondary" style={{ fontSize: 12 }}>{t('sampled')} <Timestamp value={data.receiveBytesPerSec.newestSampleAt} /></Typography.Text> : null}
        </Card>
      </Col>
    </Row>
  );
}
