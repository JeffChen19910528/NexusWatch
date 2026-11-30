import type { Facets } from '../../api/types';
import type { Field } from '../../components/EntityForm';
import { t } from '../../lib/i18n';
import { choices } from '../../lib/options';

export const DEVICE_TYPES = ['Server', 'NetworkDevice', 'Hypervisor', 'Endpoint', 'VirtualMachine'];
const ENVIRONMENTS = ['Production', 'Testing', 'Development'];

export function deviceFields(groups: Facets['groups']): Field[] {
  return [
    { name: 'name', label: t('Name'), required: true },
    { name: 'type', label: t('Type'), type: 'select', required: true, options: choices(...DEVICE_TYPES) },
    { name: 'hostname', label: t('Hostname'), help: t('Agents overwrite this with the collected value.') },
    { name: 'ipAddresses', label: t('IP addresses') },
    { name: 'environment', label: t('Environment'), help: t('For example {examples}.', { examples: ENVIRONMENTS.join(', ') }) },
    { name: 'department', label: t('Department') },
    { name: 'location', label: t('Location') },
    { name: 'groupId', label: t('Group'), type: 'select', options: groups.map((g) => ({ value: g.id, label: g.name })) },
    { name: 'tags', label: t('Tags'), type: 'tags' },
    { name: 'description', label: t('Description'), type: 'textarea' },
    { name: 'enabled', label: t('Monitoring enabled'), type: 'switch' },
  ];
}
