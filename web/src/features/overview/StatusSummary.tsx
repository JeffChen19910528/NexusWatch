import { Card, Col, Row, Statistic, Typography } from 'antd';
import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import type { Overview } from '../../api/types';
import { STATUS } from '../../components/chartTheme';
import { MISSING } from '../../lib/format';
import { t } from '../../lib/i18n';

function Stat({ title, value, color, footer, to }: { title: string; value: ReactNode; color?: string; footer?: ReactNode; to: string }) {
  return (
    <Col xs={12} md={8} xl={4}>
      <Link to={to}>
        <Card size="small" hoverable style={{ height: '100%' }}>
          <Statistic title={title} valueRender={() => <span style={color ? { color } : undefined}>{value}</span>} />
          <Typography.Text type="secondary" style={{ fontSize: 12 }}>{footer}</Typography.Text>
        </Card>
      </Link>
    </Col>
  );
}

const whenAbove = (count: number, color: string) => (count ? color : undefined);

export function StatusSummary({ data }: { data: Overview }) {
  const { devices, alerts, iis, virtualization } = data;
  return (
    <Row gutter={[12, 12]}>
      <Stat title={t('Registered devices')} value={devices.total} footer={t('{count} status unknown', { count: devices.unknown })} to="/servers" />
      <Stat title={t('Online')} value={devices.online} color={whenAbove(devices.online, STATUS.good)} to="/servers?status=Online" />
      <Stat title={t('Offline')} value={devices.offline} color={whenAbove(devices.offline, STATUS.critical)} to="/servers?status=Offline" />
      <Stat title={t('Critical alerts')} value={alerts.critical} color={whenAbove(alerts.critical, STATUS.critical)} to="/alerts" />
      <Stat title={t('Warning alerts')} value={alerts.warning} color={whenAbove(alerts.warning, '#d48806')} to="/alerts" />
      <Stat title={t('IIS availability')} value={iis ? `${iis.up}/${iis.total}` : MISSING} footer={iis ? t('websites started') : t('no site data collected')} to="/iis" />
      <Stat title={t('VM health')} value={virtualization ? `${virtualization.poweredOn}/${virtualization.totalVms}` : MISSING}
        footer={virtualization
          ? t('powered on; {connected}/{total} hypervisors connected', { connected: virtualization.hypervisorsConnected, total: virtualization.totalHypervisors })
          : t('no hypervisor data')} to="/vms" />
    </Row>
  );
}
