import { Button, Card, Form, Input } from 'antd';
import { t } from '../../lib/i18n';
import { useAction } from '../../lib/useData';

export function MyPassword() {
  const action = useAction();
  const [form] = Form.useForm();
  return (
    <Card size="small" style={{ maxWidth: 420 }} title={t('Change my password')}>
      <Form form={form} layout="vertical" onFinish={(v) => action.mutate({ method: 'post', url: '/auth/change-password', body: v, success: t('Password changed') }, { onSuccess: () => form.resetFields() })}>
        <Form.Item name="currentPassword" label={t('Current password')} rules={[{ required: true }]}><Input.Password autoComplete="current-password" /></Form.Item>
        <Form.Item name="newPassword" label={t('New password')} rules={[{ required: true, min: 12 }]}><Input.Password autoComplete="new-password" /></Form.Item>
        <Button type="primary" htmlType="submit">{t('Change password')}</Button>
      </Form>
    </Card>
  );
}
