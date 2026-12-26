import type { ReactNode } from 'react';
import { Alert, Button } from 'antd';
import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { errorText } from './Gated';

interface QueryLike {
  isError: boolean;
  error: unknown;
  data: unknown;
  refetch: () => unknown;
}

/**
 * What a query feeds. When it failed and nothing is known, only the error and "Try again" show: an empty list would claim there
 * is nothing. When an earlier answer is still there, it stays under the error. Use it around every list or table.
 */
export function Loaded({ query, children }: { query: QueryLike; children?: ReactNode }) {
  const { t } = useTranslation();
  if (!query.isError) return <>{children}</>;
  return (
    <>
      <Alert
        role="alert"
        type="warning"
        showIcon
        className="ba-gap"
        title={t('error.title')}
        description={errorText(t, query.error)}
        action={
          <Button size="small" onClick={() => void query.refetch()}>
            {t('app.retry')}
          </Button>
        }
      />
      {query.data !== undefined && children}
    </>
  );
}

/** The line under a search box that offers nothing: still looking, could not look, or nothing found. */
export function pickerText(t: TFunction, query: { isFetching: boolean; isError: boolean; error: unknown }, sourceOk = true): string {
  if (query.isFetching) return t('app.loading');
  if (query.isError) return errorText(t, query.error);
  return sourceOk ? t('common.noResults') : t('error.title');
}
