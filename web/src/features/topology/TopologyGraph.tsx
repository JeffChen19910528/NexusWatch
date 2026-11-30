import { useMemo } from 'react';
import { baseOption, INK, STATUS } from '../../components/chartTheme';
import EChart from '../../components/EChart';
import { useApp } from '../../lib/appContext';
import { t } from '../../lib/i18n';
import type { Topology, TopologyNode } from './types';

const color = (n: TopologyNode) => n.health === 'Healthy' ? STATUS.good : n.health === 'Warning' ? STATUS.warning
  : n.health === 'Critical' || n.health === 'Offline' ? STATUS.critical : STATUS.neutral;

function graphOption(data: Topology, dark: boolean) {
  const ink = dark ? INK.dark : INK.light;
  const base = baseOption(dark);
  return {
    ...base,
    tooltip: { ...base.tooltip, trigger: 'item' },
    series: [{
      type: 'graph', layout: 'force', roam: true, draggable: true, force: { repulsion: 260, edgeLength: 110 },
      label: { show: true, position: 'bottom', color: ink.primary }, edgeSymbol: ['none', 'arrow'], edgeSymbolSize: 7,
      data: [
        ...data.nodes.map((n) => ({ id: n.id, name: `${n.name}\n${t(n.health)}`, symbol: n.type === 'NetworkDevice' ? 'diamond' : 'circle', symbolSize: 26, itemStyle: { color: color(n), borderColor: ink.surface, borderWidth: 2 } })),
        ...data.virtualMachines.map((v) => ({ id: v.id, name: `${v.name}\n${t(v.powerState)}`, symbol: 'roundRect', symbolSize: 18, itemStyle: { color: v.powerState === 'poweredOn' || v.powerState === 'Running' ? STATUS.good : STATUS.neutral } })),
      ],
      links: [
        ...data.relationships.map((r) => ({ source: r.sourceDeviceId, target: r.targetDeviceId, value: `${t(r.kind)} (${t(r.origin)})` })),
        ...data.virtualMachines.map((v) => ({ source: v.hostDeviceId, target: v.id, value: `${t('hosts')} (${t('collected')})`, lineStyle: { type: 'dashed' } })),
      ],
      lineStyle: { color: ink.axis, width: 1.5 },
    }],
  };
}

export function TopologyGraph({ data }: { data: Topology }) {
  const { dark } = useApp();
  const option = useMemo(() => graphOption(data, dark), [data, dark]);
  return <EChart option={option} height={460} label={t('Infrastructure relationship graph. The tables below list the same information.')} />;
}
