import { Alert, Descriptions } from 'antd';
import { bytes, dateTime, MISSING } from '../../lib/format';
import { t } from '../../lib/i18n';
import type { PlatformDatabase } from './types';

/** The database NexusWatch itself stores its data in. */
export function PlatformDatabaseCard({ database }: { database: PlatformDatabase }) {
  const rows: Array<[string, string]> = [
    [t('Version'), database.version ? `${database.engine} ${database.version}` : MISSING],
    [t('Database size'), bytes(database.sizeBytes)],
    [t('Connections'), database.connections == null ? MISSING : t('{used} of {max} allowed', { used: database.connections, max: database.maxConnections ?? MISSING })],
    [t('Server started'), dateTime(database.startedAt)],
  ];
  return (
    <>
      {database.diagnostic ? <Alert type="warning" showIcon style={{ marginBottom: 8 }} title={database.diagnostic} /> : null}
      <Descriptions size="small" column={{ xs: 1, sm: 2, xl: 4 }} title={t('NexusWatch platform database ({name})', { name: database.name })}
        items={rows.map(([label, children]) => ({ key: label, label, children }))} />
    </>
  );
}
