import type { ReactNode } from 'react';
import type { Overview } from '../../api/types';
import { DatabaseStatus } from '../databases/DatabaseStatus';
import type { WidgetId } from './layout';
import { DeviceHealth, OpenAlerts, RecentEvents, TopConsumers } from './Lists';
import { StatusSummary } from './StatusSummary';
import { Trends } from './Trends';
import { Utilisation } from './Utilisation';

export interface WidgetContext { data: Overview; scope: { environment?: string; groupId?: string; deviceId?: string } }

/** How each widget is drawn. The type makes a widget without a renderer a compile error. */
export const RENDERERS: Record<WidgetId, (context: WidgetContext) => ReactNode> = {
  summary: ({ data }) => <StatusSummary data={data} />,
  utilization: ({ data }) => <Utilisation data={data} />,
  databases: ({ scope }) => <DatabaseStatus scope={scope} />,
  trends: ({ data, scope }) => <Trends data={data} scopeDeviceId={scope.deviceId} />,
  alerts: ({ data }) => <OpenAlerts data={data} />,
  health: ({ data }) => <DeviceHealth data={data} />,
  top: ({ data }) => <TopConsumers data={data} />,
  events: ({ data }) => <RecentEvents data={data} />,
};
