import { Button, Form, Input, InputNumber, Modal, Select, Switch } from 'antd';
import type { ReactNode } from 'react';
import { t } from '../lib/i18n';
import { useAction } from '../lib/useData';

export interface Field {
  name: string;
  /** Already translated by the caller. */
  label: string;
  type?: 'text' | 'password' | 'number' | 'switch' | 'select' | 'tags' | 'textarea';
  options?: Array<{ value: string; label: string }>;
  required?: boolean;
  help?: ReactNode;
  /** Hide the field unless the predicate matches the current values. */
  visible?: (values: Record<string, unknown>) => boolean;
}

/**
 * Form.Item injects value, onChange and id into its direct child, so everything it passes
 * must be forwarded to the real input.
 */
function Control({ field, ...injected }: { field: Field } & Record<string, unknown>) {
  switch (field.type) {
    case 'number': return <InputNumber {...injected} style={{ width: '100%' }} />;
    case 'switch': return <Switch {...injected} />;
    case 'select': return <Select {...injected} allowClear={!field.required} showSearch optionFilterProp="label" options={field.options} />;
    case 'tags': return <Select {...injected} mode="tags" tokenSeparators={[',']} />;
    case 'password': return <Input.Password {...injected} autoComplete="new-password" />;
    case 'textarea': return <Input.TextArea {...injected} rows={3} />;
    default: return <Input {...injected} />;
  }
}

/** A create/edit dialog described by data, so every form validates and reports errors the same way. */
export function EntityForm({ title, open, onClose, fields, initial, method, url, success, transform, onSaved }: {
  title: string; open: boolean; onClose: () => void; fields: Field[]; initial: object;
  method: 'post' | 'put'; url: string; success: string;
  transform?: (values: Record<string, unknown>) => unknown; onSaved?: (response: unknown) => void;
}) {
  return (
    <Modal title={title} open={open} onCancel={onClose} footer={null} destroyOnHidden width={560}>
      <Body fields={fields} initial={initial} method={method} url={url} success={success} transform={transform}
        onDone={(response) => { onClose(); onSaved?.(response); }} />
    </Modal>
  );
}

function Body({ fields, initial, method, url, success, transform, onDone }: {
  fields: Field[]; initial: object; method: 'post' | 'put'; url: string; success: string;
  transform?: (values: Record<string, unknown>) => unknown; onDone: (response: unknown) => void;
}) {
  const [form] = Form.useForm();
  const action = useAction();
  const values = (Form.useWatch([], form) ?? initial) as Record<string, unknown>;
  return (
    <Form form={form} layout="vertical" initialValues={initial} onFinish={(submitted: Record<string, unknown>) => {
      const merged = { ...(initial as Record<string, unknown>), ...submitted };
      // Cleared inputs are sent as null rather than being silently restored from the previous value.
      for (const f of fields) if (merged[f.name] === undefined || merged[f.name] === '') merged[f.name] = null;
      // "{field}" placeholders in the URL are filled from the submitted values.
      const target = url.replace(/\{(\w+)\}/g, (_, key: string) => encodeURIComponent(String(merged[key])));
      action.mutate({ method, url: target, body: transform ? transform(merged) : merged, success }, { onSuccess: onDone });
    }}>
      {fields.filter((f) => f.visible?.(values) ?? true).map((f) => (
        <Form.Item key={f.name} name={f.name} label={f.label} extra={f.help} valuePropName={f.type === 'switch' ? 'checked' : 'value'}
          rules={f.required ? [{ required: true, message: t('{label} is required.', { label: f.label }) }] : undefined}>
          <Control field={f} />
        </Form.Item>
      ))}
      <Form.Item style={{ marginBottom: 0, textAlign: 'right' }}>
        <Button type="primary" htmlType="submit" loading={action.isPending}>{t('Save')}</Button>
      </Form.Item>
    </Form>
  );
}
