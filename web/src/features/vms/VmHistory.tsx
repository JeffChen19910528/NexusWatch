import { Button, Card, Col, Row, Space } from 'antd';
import { useState } from 'react';
import { HistoryChart, RangePicker } from '../../components/HistoryChart';
import type { Range } from '../../components/HistoryChart';
import { t } from '../../lib/i18n';
import type { Vm } from './types';

/** Series are keyed by VM name and identifier, matching the server's dimension encoding. */
function vmKey(vm: Vm) {
  const escape = (v: string) => v.replaceAll('\\', '\\\\').replaceAll('|', '\\|').replaceAll('=', '\\=');
  return `vm=${escape(vm.name)}|vm_id=${escape(vm.externalId)}`;
}

export function VmHistory({ vm, onClose }: { vm: Vm; onClose: () => void }) {
  const [range, setRange] = useState<Range>({ range: '24h' });
  return (
    <Card size="small" title={t('History: {name}', { name: vm.name })}
      extra={<Space wrap><RangePicker value={range} onChange={setRange} /><Button size="small" onClick={onClose}>{t('Close')}</Button></Space>}>
      <Row gutter={[12, 12]}>
        <Col xs={24} xl={12}><HistoryChart title={t('CPU used')} deviceId={vm.deviceId} metric="vm.cpu_usage_percent" dimensionKey={vmKey(vm)} range={range} height={200} /></Col>
        <Col xs={24} xl={12}><HistoryChart title={t('Guest memory used')} deviceId={vm.deviceId} metric="vm.guest_memory_usage_percent" dimensionKey={vmKey(vm)} range={range} height={200} /></Col>
      </Row>
    </Card>
  );
}
