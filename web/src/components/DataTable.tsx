import { Empty, Table } from 'antd';
import type { TableProps } from 'antd';
import { t } from '../lib/i18n';

export function DataTable<T extends object>(props: TableProps<T>) {
  return <Table<T> size="small" scroll={{ x: 'max-content' }} locale={{ emptyText: <Empty description={t('Nothing to show.')} /> }} {...props} />;
}
