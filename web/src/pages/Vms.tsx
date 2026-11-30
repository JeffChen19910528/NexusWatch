import { Alert, Button, Flex } from 'antd';
import { useState } from 'react';
import { PageHeader } from '../components/PageHeader';
import { HypervisorForm } from '../features/vms/HypervisorForm';
import { Hypervisors } from '../features/vms/Hypervisors';
import type { Hv, Vm } from '../features/vms/types';
import { VmHistory } from '../features/vms/VmHistory';
import { VmTable } from '../features/vms/VmTable';
import { useApp } from '../lib/appContext';
import { t } from '../lib/i18n';

export default function Vms() {
  const { can } = useApp();
  const [editing, setEditing] = useState<Hv | 'new' | null>(null);
  const [selected, setSelected] = useState<Vm | null>(null);

  return (
    <>
      <PageHeader title={t('Virtual machines')} extra={can('probes.manage') ? <Button type="primary" onClick={() => setEditing('new')}>{t('Add vSphere connection')}</Button> : null} />
      <Flex vertical gap={16}>
        <Alert type="info" showIcon title={t('Monitoring is read-only. Host figures describe the physical host; VM figures separate what is allocated from what is actually consumed. Hyper-V hosts are reported by the Windows agent.')} />
        <Hypervisors onEdit={setEditing} />
        <VmTable onSelect={setSelected} />
        {selected ? <VmHistory vm={selected} onClose={() => setSelected(null)} /> : null}
      </Flex>
      <HypervisorForm editing={editing} onClose={() => setEditing(null)} />
    </>
  );
}
