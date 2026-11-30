import { Button, Flex } from 'antd';
import { useState } from 'react';
import { EntityForm } from '../components/EntityForm';
import { PageHeader } from '../components/PageHeader';
import { AgentTable } from '../features/agents/AgentTable';
import type { AgentRow } from '../features/agents/AgentTable';
import { EnrollAgent } from '../features/agents/EnrollAgent';
import { EnrollmentTokens } from '../features/agents/EnrollmentTokens';
import { useApp } from '../lib/appContext';
import { t } from '../lib/i18n';

export default function Agents() {
  const { can } = useApp();
  const manage = can('agents.manage');
  const [creating, setCreating] = useState(false);
  const [editing, setEditing] = useState<AgentRow | null>(null);
  return (
    <>
      <PageHeader title={t('Agent management')} extra={manage ? <Button type="primary" onClick={() => setCreating(true)}>{t('Enroll an agent')}</Button> : null} />
      <Flex vertical gap={16}>
        <AgentTable onEditPolicy={setEditing} />
        {manage ? <EnrollmentTokens /> : null}
      </Flex>
      <EnrollAgent open={creating} onClose={() => setCreating(false)} />
      <EntityForm title={t('Agent policy')} open={editing !== null} onClose={() => setEditing(null)} method="put" url={`/agents/${editing?.id}`} success={t('Policy saved')}
        initial={editing ?? {}} transform={(v) => ({ collectionIntervalSeconds: v.collectionIntervalSeconds, clearCertificateBinding: v.clearCertificateBinding ?? false })}
        fields={[
          { name: 'collectionIntervalSeconds', label: t('Collection interval (seconds)'), type: 'number', help: t('Empty uses the agent configuration.') },
          ...(editing?.certificateBound ? [{ name: 'clearCertificateBinding', label: t('Remove client certificate binding'), type: 'switch' as const }] : []),
        ]} />
    </>
  );
}
