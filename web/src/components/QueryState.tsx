import { Alert, Button, Empty, Skeleton } from 'antd';
import type { ReactNode } from 'react';
import { errorMessage } from '../api/client';
import { formatLocale, t } from '../lib/i18n';

interface QueryLike<T> {
  data: T | undefined; error: unknown; isPending: boolean; dataUpdatedAt: number; refetch: () => unknown;
}

/** Consistent loading, error and empty states. A failed refresh keeps the last data but says so. */
export function QueryState<T>({ query, isEmpty, emptyText, children }: {
  query: QueryLike<T>; isEmpty?: (data: T) => boolean; emptyText?: ReactNode; children: (data: T) => ReactNode;
}) {
  if (query.data === undefined) {
    if (query.error) {
      return <Alert type="error" showIcon title={t('Could not load data')} description={errorMessage(query.error)}
        action={<Button onClick={() => void query.refetch()}>{t('Retry')}</Button>} />;
    }
    return <Skeleton active paragraph={{ rows: 4 }} />;
  }
  return (
    <>
      {query.error ? (
        <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={t('Refresh failed: {reason} Showing data loaded at {time}.', {
          reason: errorMessage(query.error), time: new Date(query.dataUpdatedAt).toLocaleTimeString(formatLocale()),
        })} />
      ) : null}
      {isEmpty?.(query.data) ? <Empty description={emptyText ?? t('No data has been collected yet.')} /> : children(query.data)}
    </>
  );
}
