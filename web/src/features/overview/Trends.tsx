import { Card, Col, Empty, Row, Select, Space } from 'antd';
import { useState } from 'react';
import type { Overview } from '../../api/types';
import { HistoryChart, RangePicker } from '../../components/HistoryChart';
import type { Range } from '../../components/HistoryChart';
import { t } from '../../lib/i18n';
import { useDeviceOptions } from '../devices/useDeviceOptions';

export function Trends({ data, scopeDeviceId }: { data: Overview; scopeDeviceId?: string }) {
  const [chosen, setChosen] = useState<string>();
  const [range, setRange] = useState<Range>({ range: '1h' });
  const devices = useDeviceOptions();
  const selected = chosen ?? scopeDeviceId ?? data.topMemory[0]?.deviceId;
  if (!selected) return <Card size="small"><Empty description={t('Trends appear once an agent reports metrics.')} /></Card>;
  return (
    <Card size="small" title={t('Trends')} extra={
      <Space wrap>
        <Select aria-label={t('Trend device')} style={{ width: 200 }} value={selected} onChange={setChosen} options={devices} />
        <RangePicker value={range} onChange={setRange} />
      </Space>}>
      <Row gutter={[12, 12]}>
        <Col xs={24} xl={12}><HistoryChart title={t('CPU utilisation')} deviceId={selected} metric="cpu.usage_percent" range={range} height={220} /></Col>
        <Col xs={24} xl={12}><HistoryChart title={t('Memory utilisation')} deviceId={selected} metric="memory.usage_percent" range={range} height={220} /></Col>
      </Row>
    </Card>
  );
}
