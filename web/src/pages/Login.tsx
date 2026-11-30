import { Alert, Button, Card, Flex, Form, Input, Typography } from 'antd';
import { useState } from 'react';
import { errorMessage, http } from '../api/client';
import { LanguageSwitch } from '../app/LanguageSwitch';
import { t } from '../lib/i18n';
import type { Language } from '../lib/i18n';

export default function Login({ onSignedIn, onLanguage }: { onSignedIn: () => Promise<unknown> | void; onLanguage?: (language: Language) => void }) {
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);
  const submit = async (values: { email: string; password: string }) => {
    setBusy(true);
    setError(undefined);
    try {
      await http.post('/auth/login', values);
      await onSignedIn();
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  };
  return (
    <Flex align="center" justify="center" style={{ minHeight: '100vh', padding: 16 }}>
      <Card style={{ width: 380 }}>
        <Flex justify="space-between" align="center" gap={8}>
          <Typography.Title level={3} style={{ margin: 0 }}>NexusWatch</Typography.Title>
          {onLanguage ? <LanguageSwitch onChange={onLanguage} /> : null}
        </Flex>
        <Typography.Paragraph type="secondary">{t('Infrastructure monitoring')}</Typography.Paragraph>
        {error ? <Alert type="error" showIcon title={t(error)} style={{ marginBottom: 12 }} /> : null}
        <Form layout="vertical" onFinish={submit}>
          <Form.Item name="email" label={t('Email')} rules={[{ required: true, message: t('Email is required.') }]}><Input autoComplete="username" /></Form.Item>
          <Form.Item name="password" label={t('Password')} rules={[{ required: true, message: t('Password is required.') }]}><Input.Password autoComplete="current-password" /></Form.Item>
          <Button type="primary" htmlType="submit" block loading={busy}>{t('Sign in')}</Button>
        </Form>
      </Card>
    </Flex>
  );
}
