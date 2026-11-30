import { Alert, Button, Modal, Typography } from 'antd';
import { useState } from 'react';
import { EntityForm } from '../../components/EntityForm';
import { dateTime } from '../../lib/format';
import { t } from '../../lib/i18n';
import { useDeviceOptions } from '../devices/useDeviceOptions';

/** Creates an enrollment token and shows it once. */
export function EnrollAgent({ open, onClose }: { open: boolean; onClose: () => void }) {
  const devices = useDeviceOptions();
  const [issued, setIssued] = useState<{ token: string; expiresAt: string } | null>(null);
  return (
    <>
      <EntityForm title={t('Create enrollment token')} open={open} onClose={onClose} method="post" url="/agents/enrollment-tokens" success={t('Token created')}
        initial={{ validHours: 24 }} onSaved={(r) => setIssued(r as { token: string; expiresAt: string })}
        fields={[
          { name: 'description', label: t('Description'), required: true },
          { name: 'validHours', label: t('Valid for (hours, up to 168)'), type: 'number', required: true },
          { name: 'deviceId', label: t('Attach to an existing device'), type: 'select', options: devices, help: t('Leave empty to create a new device from the agent hostname.') },
        ]} />
      <Modal title={t('Enrollment token')} open={issued !== null} footer={<Button onClick={() => setIssued(null)}>{t('Done')}</Button>} onCancel={() => setIssued(null)}>
        <Alert type="warning" showIcon title={t('Copy it now. It is shown only once, works for one agent, and expires.')} style={{ marginBottom: 12 }} />
        <Typography.Paragraph copyable={{ text: issued?.token }} code style={{ wordBreak: 'break-all' }}>{issued?.token}</Typography.Paragraph>
        <Typography.Text type="secondary">{t('Expires {time}. The Windows and Linux installers prompt for it.', { time: dateTime(issued?.expiresAt) })}</Typography.Text>
      </Modal>
    </>
  );
}
