import { Button, Checkbox, Drawer, Flex, Space } from 'antd';
import { t } from '../../lib/i18n';
import { WIDGETS } from './layout';
import type { WidgetId } from './layout';

export function CustomizeDrawer({ open, onClose, order, hidden, onChange }: {
  open: boolean; onClose: () => void; order: WidgetId[]; hidden: Set<string>; onChange: (order: WidgetId[], hidden: Set<string>) => void;
}) {
  const move = (index: number, delta: number) => {
    const next = [...order];
    const [item] = next.splice(index, 1);
    next.splice(index + delta, 0, item!);
    onChange(next, hidden);
  };
  const show = (id: WidgetId, visible: boolean) => {
    const next = new Set(hidden);
    if (visible) next.delete(id); else next.add(id);
    onChange(order, next);
  };
  return (
    <Drawer title={t('Customise dashboard')} open={open} onClose={onClose}>
      {order.map((id, i) => (
        <Flex key={id} justify="space-between" align="center" style={{ marginBottom: 8 }}>
          <Checkbox checked={!hidden.has(id)} onChange={(e) => show(id, e.target.checked)}>{t(WIDGETS[id])}</Checkbox>
          <Space>
            <Button size="small" aria-label={t('Move {name} up', { name: t(WIDGETS[id]) })} disabled={i === 0} onClick={() => move(i, -1)}>↑</Button>
            <Button size="small" aria-label={t('Move {name} down', { name: t(WIDGETS[id]) })} disabled={i === order.length - 1} onClick={() => move(i, 1)}>↓</Button>
          </Space>
        </Flex>
      ))}
    </Drawer>
  );
}
