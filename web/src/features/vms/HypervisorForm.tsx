import { EntityForm } from '../../components/EntityForm';
import type { Field } from '../../components/EntityForm';
import { t } from '../../lib/i18n';
import { useDeviceOptions } from '../devices/useDeviceOptions';
import type { Hv } from './types';

function hypervisorFields(devices: Field['options']): Field[] {
  return [
    { name: 'deviceId', label: t('Inventory device'), type: 'select', required: true, options: devices },
    { name: 'name', label: t('Connection name'), required: true },
    { name: 'endpoint', label: t('Endpoint URL'), required: true, help: 'https://vcenter.example.com' },
    { name: 'username', label: t('User name'), required: true, help: t('Use an account with the Read-only role.') },
    { name: 'password', label: t('Password'), type: 'password', help: t('Stored encrypted. Leave empty to keep the stored password.') },
    { name: 'certificateThumbprint', label: t('Certificate SHA-256 thumbprint'), help: t('Only for a self-signed endpoint certificate. Verify it out of band.') },
    { name: 'intervalSeconds', label: t('Interval (seconds)'), type: 'number', required: true },
    { name: 'enabled', label: t('Enabled'), type: 'switch' },
  ];
}

export function HypervisorForm({ editing, onClose }: { editing: Hv | 'new' | null; onClose: () => void }) {
  const devices = useDeviceOptions();
  const existing = editing && editing !== 'new' ? editing : null;
  return (
    <EntityForm title={t('vSphere / ESXi connection')} open={editing !== null} onClose={onClose}
      method={editing === 'new' ? 'post' : 'put'} url={existing ? `/hypervisors/${existing.id}` : '/hypervisors'} success={t('Connection saved')}
      initial={existing ?? { intervalSeconds: 60, enabled: true }}
      transform={(v) => ({ ...v, enabled: v.enabled ?? true })}
      fields={hypervisorFields(devices)} />
  );
}
