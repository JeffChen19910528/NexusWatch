import { PageHeader } from '../components/PageHeader';
import { AlertTable } from '../features/alerts/AlertTable';
import { t } from '../lib/i18n';

export default function Alerts() {
  return (
    <>
      <PageHeader title={t('Alert center')} />
      <AlertTable />
    </>
  );
}
