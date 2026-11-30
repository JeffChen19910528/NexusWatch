import { msg } from '../../lib/i18n';

/** Every dashboard widget, in its default order. To add one, name it here and render it in registry.tsx. */
export const WIDGETS = {
  summary: msg('Status summary'),
  utilization: msg('Fleet utilisation'),
  databases: msg('Database status'),
  trends: msg('Time-series trends'),
  alerts: msg('Open alerts'),
  health: msg('Device health'),
  top: msg('Top resource consumers'),
  events: msg('Recent system events'),
} as const;

export type WidgetId = keyof typeof WIDGETS;
export interface Layout { order?: string[]; hidden?: string[] }

/** Applies a saved layout, tolerating unknown ids and adding widgets introduced after it was saved. */
export function resolveLayout(layout: Layout | undefined): { order: WidgetId[]; hidden: Set<string> } {
  const known = Object.keys(WIDGETS) as WidgetId[];
  const order = (layout?.order ?? []).filter((id): id is WidgetId => (known as string[]).includes(id));
  // A widget added after the layout was saved goes next to its neighbour in the default order, not to the bottom.
  known.forEach((id, index) => {
    if (order.includes(id)) return;
    const previous = known.slice(0, index).reverse().find((k) => order.includes(k));
    order.splice(previous ? order.indexOf(previous) + 1 : order.length, 0, id);
  });
  return { order, hidden: new Set(layout?.hidden ?? []) };
}
