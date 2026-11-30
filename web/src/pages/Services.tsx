import { Card, Flex, Typography } from 'antd';
import { PageHeader } from '../components/PageHeader';
import { ProbeTable } from '../features/network/ProbeTable';
import { ServiceTable } from '../features/services/ServiceTable';
import { t } from '../lib/i18n';

export default function Services() {
  return (
    <>
      <PageHeader title={t('Services')} />
      <Flex vertical gap={16}>
        <Card size="small" title={t('Operating system services')}>
          <Typography.Paragraph type="secondary">{t('Watched services record availability history and raise alerts. Monitoring is read-only; NexusWatch never starts or stops a service.')}</Typography.Paragraph>
          <ServiceTable />
        </Card>
        <Card size="small" title={t('Endpoint services (SQL Server, HTTP APIs, TCP ports, DNS)')}><ProbeTable /></Card>
      </Flex>
    </>
  );
}
