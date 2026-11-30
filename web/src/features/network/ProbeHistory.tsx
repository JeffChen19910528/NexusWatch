import { Button, Card, Col, Row, Space } from 'antd';
import { useState } from 'react';
import { HistoryChart, RangePicker } from '../../components/HistoryChart';
import type { Range } from '../../components/HistoryChart';
import { t } from '../../lib/i18n';

export function ProbeHistory({ probe, onClose }: { probe: { name: string; deviceId: string; dimensionKey: string }; onClose: () => void }) {
  const [range, setRange] = useState<Range>({ range: '24h' });
  return (
    <Card size="small" style={{ marginTop: 12 }} title={t('History: {name}', { name: probe.name })}
      extra={<Space wrap><RangePicker value={range} onChange={setRange} /><Button size="small" onClick={onClose}>{t('Close')}</Button></Space>}>
      <Row gutter={[12, 12]}>
        <Col xs={24} xl={12}><HistoryChart title={t('Availability')} deviceId={probe.deviceId} metric="probe.up" dimensionKey={probe.dimensionKey} range={range} height={200} /></Col>
        <Col xs={24} xl={12}><HistoryChart title={t('Response time')} deviceId={probe.deviceId} metric="probe.response_ms" dimensionKey={probe.dimensionKey} range={range} height={200} /></Col>
      </Row>
    </Card>
  );
}
