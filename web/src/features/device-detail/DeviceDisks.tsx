import { Card } from 'antd';
import type { DeviceDetail, Disk } from '../../api/types';
import { DataTable } from '../../components/DataTable';
import { StatusTag } from '../../components/StatusTag';
import { bytes, dateTime, MISSING } from '../../lib/format';
import { t } from '../../lib/i18n';

export function DeviceDisks({ disks }: { disks: DeviceDetail['disks'] }) {
  return (
    <Card size="small" title={t('Disks (inventory collected {time})', { time: dateTime(disks?.collectedAt) })}>
      <DataTable<Disk> rowKey={(r) => r.kind + r.name} dataSource={disks?.data ?? []} pagination={false} columns={[
        { title: t('Disk'), dataIndex: 'name' }, { title: t('Kind'), dataIndex: 'kind' },
        { title: t('File system / model'), render: (_, r) => r.fileSystem ?? r.model ?? MISSING },
        { title: t('Total'), render: (_, r) => bytes(r.totalBytes) }, { title: t('Free'), render: (_, r) => bytes(r.freeBytes) },
        { title: t('Health'), render: (_, r) => r.healthStatus ? <StatusTag value={r.healthStatus} /> : t('Not reported') },
        { title: t('Health source / diagnostic'), dataIndex: 'healthDiagnostic', render: (v: string) => <div style={{ whiteSpace: 'normal', maxWidth: 360 }}>{v}</div> },
      ]} />
    </Card>
  );
}
