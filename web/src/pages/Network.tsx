import { Col, Flex, Row, Select, Space, Tabs, Typography } from 'antd';
import { useState } from 'react';
import { HistoryChart, RangePicker } from '../components/HistoryChart';
import type { Range } from '../components/HistoryChart';
import { PageHeader } from '../components/PageHeader';
import { useDeviceOptions } from '../features/devices/useDeviceOptions';
import { InterfaceTable } from '../features/network/InterfaceTable';
import { ProbeTable } from '../features/network/ProbeTable';
import { SnmpDevices } from '../features/network/SnmpDevices';
import { msg, t } from '../lib/i18n';

const TRAFFIC_CHARTS: Array<[string, string]> = [
  [msg('Agent receive'), 'network.receive_bytes_per_sec'], [msg('Agent transmit'), 'network.transmit_bytes_per_sec'],
  [msg('SNMP interface receive'), 'snmp.interface_receive_bytes_per_sec'], [msg('SNMP interface transmit'), 'snmp.interface_transmit_bytes_per_sec'],
  [msg('SNMP interface utilisation'), 'snmp.interface_utilization_percent'], [msg('SNMP device CPU'), 'snmp.cpu_usage_percent'],
];

function TrafficHistory() {
  const devices = useDeviceOptions();
  const [device, setDevice] = useState<string>();
  const [range, setRange] = useState<Range>({ range: '1h' });
  return (
    <Flex vertical gap={12}>
      <Space wrap>
        <Select showSearch optionFilterProp="label" placeholder={t('Choose a device')} aria-label={t('Traffic device')} style={{ width: 240 }} options={devices} value={device} onChange={setDevice} />
        <RangePicker value={range} onChange={setRange} />
      </Space>
      {device ? (
        <Row gutter={[12, 12]}>
          {TRAFFIC_CHARTS.map(([title, metric]) => <Col key={metric} xs={24} xl={12}><HistoryChart title={t(title)} metric={metric} deviceId={device} range={range} height={220} /></Col>)}
        </Row>
      ) : <Typography.Text type="secondary">{t('Select a device to see per-interface history.')}</Typography.Text>}
    </Flex>
  );
}

export default function Network() {
  return (
    <>
      <PageHeader title={t('Network monitoring')} />
      <Tabs destroyOnHidden items={[
        { key: 'probes', label: t('Availability checks'), children: <ProbeTable /> },
        { key: 'traffic', label: t('Traffic history'), children: <TrafficHistory /> },
        { key: 'interfaces', label: t('Interfaces'), children: <InterfaceTable /> },
        { key: 'snmp', label: t('SNMP devices'), children: <SnmpDevices /> },
      ]} />
    </>
  );
}
