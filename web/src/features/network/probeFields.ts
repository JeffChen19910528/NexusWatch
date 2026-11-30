import type { Field } from '../../components/EntityForm';
import { t } from '../../lib/i18n';
import { choices } from '../../lib/options';

export const PROBE_TYPES = ['Icmp', 'Tcp', 'Http', 'Dns', 'SqlServer'];

export function probeFields(devices: Field['options']): Field[] {
  return [
    { name: 'deviceId', label: t('Device'), type: 'select', required: true, options: devices, help: t('Create the device under Servers first.') },
    { name: 'name', label: t('Check name'), required: true },
    { name: 'type', label: t('Type'), type: 'select', required: true, options: choices(...PROBE_TYPES) },
    { name: 'target', label: t('Target'), required: true, help: t('One host or IP address; a full URL for HTTP. For DNS this is the DNS server.') },
    { name: 'port', label: t('Port'), type: 'number', visible: (v) => ['Tcp', 'Dns', 'SqlServer'].includes(String(v.type)) },
    { name: 'expectation', label: t('Expectation'), help: t('DNS: record name to resolve. HTTP: exact status code (optional).'), visible: (v) => ['Dns', 'Http'].includes(String(v.type)) },
    { name: 'intervalSeconds', label: t('Interval (seconds)'), type: 'number', required: true },
    { name: 'timeoutMs', label: t('Timeout (ms)'), type: 'number', required: true },
    { name: 'retries', label: t('Retries'), type: 'number', required: true },
    { name: 'enabled', label: t('Enabled'), type: 'switch' },
  ];
}
