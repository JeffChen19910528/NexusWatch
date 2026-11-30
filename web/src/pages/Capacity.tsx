import { Card, Flex, Segmented, Typography } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { DataTable } from '../components/DataTable';
import { PageHeader } from '../components/PageHeader';
import { QueryState } from '../components/QueryState';
import { StatusTag } from '../components/StatusTag';
import { ForecastCell } from '../features/capacity/ForecastCell';
import type { DiskForecast } from '../features/capacity/ForecastCell';
import { bytes, dateTime, MISSING, percent } from '../lib/format';
import { t } from '../lib/i18n';
import { useData } from '../lib/useData';

interface Resources {
  days: number; note: string;
  items: Array<{ deviceId: string; deviceName: string; metric: string; average: number; p95: number; peak: number; peakAt: string; percentOfTimeAbove80: number; coveragePercent: number }>;
}
interface Allocation {
  id: string; name: string; provider: string; connected: boolean; vmCount: number; hostLogicalCores?: number; hostMemoryBytes?: number;
  allocatedVcpu?: number; allocatedMemoryBytes?: number; vcpuPerLogicalCore?: number; memoryAllocationPercent?: number;
  hostCpuUsagePercent?: number; hostMemoryUsagePercent?: number; collectedAt?: string;
}

function Ranking({ title, data, metric }: { title: string; data: Resources; metric: string }) {
  return (
    <Card size="small" title={title}>
      <DataTable rowKey="deviceId" dataSource={data.items.filter((i) => i.metric === metric)} pagination={{ pageSize: 10, hideOnSinglePage: true }} columns={[
        { title: t('Device'), render: (_, r) => <Link to={`/devices/${r.deviceId}`}>{r.deviceName}</Link> },
        { title: t('Average'), dataIndex: 'average', align: 'right', render: (v: number) => percent(v), sorter: (a, b) => a.average - b.average },
        { title: t('95th percentile'), dataIndex: 'p95', align: 'right', render: (v: number) => percent(v), sorter: (a, b) => a.p95 - b.p95, defaultSortOrder: 'descend' },
        { title: t('Historical peak'), dataIndex: 'peak', align: 'right', render: (v: number) => percent(v), sorter: (a, b) => a.peak - b.peak },
        { title: t('Peak at'), dataIndex: 'peakAt', render: (v: string) => dateTime(v) },
        { title: t('Time at 80% or more'), dataIndex: 'percentOfTimeAbove80', align: 'right', render: (v: number) => percent(v) },
        { title: t('Data coverage'), dataIndex: 'coveragePercent', align: 'right', render: (v: number) => <>{percent(v)} {v < 50 ? <StatusTag value="Partial" /> : null}</> },
      ]} />
    </Card>
  );
}

function VmAllocation() {
  const query = useData<Allocation[]>('/capacity/virtualization');
  return (
    <Card size="small" title={t('VM resource allocation')}>
      <QueryState query={query} isEmpty={(d) => d.length === 0} emptyText={t('No hypervisor data has been collected.')}>
        {(data) => (
          <DataTable<Allocation> rowKey="id" dataSource={data} pagination={false} columns={[
            { title: t('Hypervisor'), dataIndex: 'name' }, { title: t('VMs'), dataIndex: 'vmCount' },
            { title: t('vCPU allocated'), render: (_, r) => t('{vcpu} on {threads} threads', { vcpu: r.allocatedVcpu ?? MISSING, threads: r.hostLogicalCores ?? MISSING }) },
            { title: t('vCPU per thread'), render: (_, r) => r.vcpuPerLogicalCore?.toFixed(2) ?? MISSING },
            { title: t('Memory allocated'), render: (_, r) => t('{used} of {total} ({percent})', { used: bytes(r.allocatedMemoryBytes), total: bytes(r.hostMemoryBytes), percent: percent(r.memoryAllocationPercent) }) },
            { title: t('Host CPU actually used'), render: (_, r) => percent(r.hostCpuUsagePercent) },
            { title: t('Host memory actually used'), render: (_, r) => percent(r.hostMemoryUsagePercent) },
            { title: t('Collected'), dataIndex: 'collectedAt', render: (v?: string) => dateTime(v) },
          ]} />
        )}
      </QueryState>
    </Card>
  );
}

export default function Capacity() {
  const [days, setDays] = useState(7);
  const resources = useData<Resources>('/capacity/resources', { days });
  const disks = useData<DiskForecast[]>('/capacity/disks');
  return (
    <>
      <PageHeader title={t('Capacity planning')} updatedAt={resources.dataUpdatedAt} extra={
        <Segmented aria-label={t('Analysis window')} value={days} onChange={(v) => setDays(Number(v))} options={[1, 7, 14, 30].map((d) => ({ value: d, label: t('{days} days', { days: d }) }))} />} />
      <Flex vertical gap={16}>
        <QueryState query={resources} isEmpty={(d) => d.items.length === 0} emptyText={t('Utilisation statistics appear after the first 5-minute rollups.')}>
          {(data) => (
            <Flex vertical gap={16}>
              <Typography.Text type="secondary">{t(data.note)}</Typography.Text>
              <Ranking title={t('CPU utilisation ranking')} data={data} metric="cpu.usage_percent" />
              <Ranking title={t('Memory pressure')} data={data} metric="memory.usage_percent" />
            </Flex>
          )}
        </QueryState>
        <Card size="small" title={t('Disk capacity forecast')}>
          <QueryState query={disks} isEmpty={(d) => d.length === 0}>
            {(data) => (
              <DataTable<DiskForecast> rowKey={(r) => r.deviceId + r.dimensionKey} dataSource={data} pagination={{ pageSize: 10, hideOnSinglePage: true }} columns={[
                { title: t('Device'), dataIndex: 'deviceName' }, { title: t('Volume'), dataIndex: 'disk' }, { title: t('Usage'), render: (_, r) => percent(r.usagePercent) },
                { title: t('Estimate'), render: (_, r) => <ForecastCell forecast={r.forecast} /> },
                { title: t('History used'), render: (_, r) => t('{points} hourly points, {days} days', { points: r.forecast.pointCount, days: r.forecast.spanDays.toFixed(1) }) },
              ]} />
            )}
          </QueryState>
        </Card>
        <VmAllocation />
      </Flex>
    </>
  );
}
