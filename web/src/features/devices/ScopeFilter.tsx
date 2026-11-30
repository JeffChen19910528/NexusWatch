import { Select } from 'antd';
import type { Facets } from '../../api/types';
import { t } from '../../lib/i18n';
import { useData } from '../../lib/useData';

export interface ScopeValue { environment?: string; groupId?: string }

export function ScopeFilter({ value, onChange }: { value: ScopeValue; onChange: (v: ScopeValue) => void }) {
  const { data } = useData<Facets>('/devices/facets');
  return (
    <>
      <Select allowClear placeholder={t('All environments')} aria-label={t('Environment filter')} style={{ width: 180 }} value={value.environment}
        onChange={(environment) => onChange({ ...value, environment })}
        options={(data?.environments ?? []).map((e) => ({ value: e, label: e }))} />
      <Select allowClear placeholder={t('All groups')} aria-label={t('Group filter')} style={{ width: 160 }} value={value.groupId}
        onChange={(groupId) => onChange({ ...value, groupId })}
        options={(data?.groups ?? []).map((g) => ({ value: g.id, label: g.name }))} />
    </>
  );
}
