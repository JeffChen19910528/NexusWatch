import { Button, Popconfirm, Space } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { DataTable } from '../../components/DataTable';
import { EntityForm } from '../../components/EntityForm';
import type { Field } from '../../components/EntityForm';
import { QueryState } from '../../components/QueryState';
import { StatusTag } from '../../components/StatusTag';
import { Timestamp } from '../../components/Timestamp';
import { useApp } from '../../lib/appContext';
import { MISSING } from '../../lib/format';
import { t } from '../../lib/i18n';
import { choices } from '../../lib/options';
import { useAction, useData } from '../../lib/useData';
import { useDeviceOptions } from '../devices/useDeviceOptions';

interface SnmpDevice {
  deviceId: string; deviceName: string; address: string; port: number; version: string; allowLegacyV2c: boolean; username?: string;
  authProtocol?: string; privacyProtocol?: string; intervalSeconds: number; timeoutMs: number; retries: number; enabled: boolean;
  lastPolled?: string; reachable?: boolean; diagnostic?: string; systemDescription?: string;
}

function snmpFields(devices: Field['options']): Field[] {
  const v3 = (v: Record<string, unknown>) => v.version === 'v3';
  const v2c = (v: Record<string, unknown>) => v.version === 'v2c';
  const keep = t('Leave empty to keep the stored value.');
  return [
    { name: 'deviceId', label: t('Device'), type: 'select', required: true, options: devices },
    { name: 'address', label: t('Address'), required: true },
    { name: 'port', label: t('Port'), type: 'number', required: true },
    { name: 'version', label: t('SNMP version'), type: 'select', required: true, options: [{ value: 'v3', label: t('v3 (recommended)') }, { value: 'v2c', label: t('v2c (legacy, unencrypted)') }] },
    { name: 'allowLegacyV2c', label: t('I accept that v2c sends the community string unencrypted'), type: 'switch', visible: v2c },
    { name: 'community', label: t('Community'), type: 'password', visible: v2c, help: keep },
    { name: 'username', label: t('User name'), visible: v3 },
    { name: 'authProtocol', label: t('Authentication protocol'), type: 'select', options: choices('SHA256', 'SHA512', 'SHA1', 'MD5'), visible: v3 },
    { name: 'authPassword', label: t('Authentication password'), type: 'password', visible: v3, help: keep },
    { name: 'privacyProtocol', label: t('Privacy protocol'), type: 'select', options: choices('AES', 'AES256', 'DES'), visible: v3 },
    { name: 'privacyPassword', label: t('Privacy password'), type: 'password', visible: v3, help: keep },
    { name: 'intervalSeconds', label: t('Interval (seconds)'), type: 'number', required: true },
    { name: 'timeoutMs', label: t('Timeout (ms)'), type: 'number', required: true },
    { name: 'retries', label: t('Retries'), type: 'number', required: true },
    { name: 'enabled', label: t('Enabled'), type: 'switch' },
  ];
}

export function SnmpDevices() {
  const { can } = useApp();
  const devices = useDeviceOptions();
  const query = useData<SnmpDevice[]>('/network/devices');
  const action = useAction();
  const [editing, setEditing] = useState<SnmpDevice | 'new' | null>(null);
  return (
    <>
      {can('probes.manage') ? <Button type="primary" style={{ marginBottom: 12 }} onClick={() => setEditing('new')}>{t('Add SNMP device')}</Button> : null}
      <QueryState query={query} isEmpty={(d) => d.length === 0} emptyText={t('No SNMP devices are configured.')}>
        {(data) => (
          <DataTable<SnmpDevice> rowKey="deviceId" dataSource={data} columns={[
            { title: t('Device'), render: (_, r) => <Link to={`/devices/${r.deviceId}`}>{r.deviceName}</Link> },
            { title: t('Address'), render: (_, r) => `${r.address}:${r.port}` }, { title: t('Version'), dataIndex: 'version' },
            { title: t('Reachability'), render: (_, r) => r.lastPolled ? <StatusTag value={r.reachable ? 'Up' : 'Down'} /> : t('Not polled yet') },
            { title: t('Description'), dataIndex: 'systemDescription', render: (v?: string) => <div style={{ maxWidth: 260, whiteSpace: 'normal' }}>{v ?? MISSING}</div> },
            { title: t('Diagnostic'), dataIndex: 'diagnostic', render: (v?: string) => <div style={{ maxWidth: 300, whiteSpace: 'normal' }}>{v ?? MISSING}</div> },
            { title: t('Polled'), dataIndex: 'lastPolled', render: (v?: string) => <Timestamp value={v} /> },
            ...(can('probes.manage') ? [{
              title: t('Actions'), render: (_: unknown, r: SnmpDevice) => (
                <Space>
                  <Button size="small" onClick={() => setEditing(r)}>{t('Edit')}</Button>
                  <Popconfirm title={t('Remove SNMP monitoring?')} onConfirm={() => action.mutate({ method: 'delete', url: `/network/devices/${r.deviceId}/snmp`, success: t('Removed') })}><Button size="small" danger>{t('Remove')}</Button></Popconfirm>
                </Space>),
            }] : []),
          ]} />
        )}
      </QueryState>
      <EntityForm title={t('SNMP settings')} open={editing !== null} onClose={() => setEditing(null)} fields={snmpFields(devices)}
        initial={editing && editing !== 'new' ? editing : { version: 'v3', port: 161, intervalSeconds: 60, timeoutMs: 3000, retries: 1, enabled: true, authProtocol: 'SHA256', privacyProtocol: 'AES' }}
        method="put" url="/network/devices/{deviceId}/snmp" success={t('SNMP settings saved')}
        transform={(v) => ({ ...v, allowLegacyV2c: v.allowLegacyV2c ?? false, enabled: v.enabled ?? true })} />
    </>
  );
}
