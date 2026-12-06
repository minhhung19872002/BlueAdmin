import { Alert, Button } from 'antd';
import { useTranslation } from 'react-i18next';

/** States of one source (D3 SourceResult); one failing source shows here and never breaks the page. */
export type SourceStateName =
  | 'Ok'
  | 'Unsupported'
  | 'Unavailable'
  | 'Forbidden'
  | 'NotFound'
  | 'Rejected'
  | 'Incompatible'
  | 'NotConfigured'
  | 'TokenUnavailable'
  | 'AwaitingBlueId';

export interface SourceResult<T> {
  state: SourceStateName;
  system: string;
  value?: T | null;
  code?: string | null;
  request?: string | null;
  adminUrl?: string | null;
}

const severity: Record<SourceStateName, 'info' | 'warning' | 'error'> = {
  Ok: 'info',
  Unsupported: 'info',
  AwaitingBlueId: 'info',
  NotConfigured: 'info',
  Unavailable: 'warning',
  TokenUnavailable: 'warning',
  Incompatible: 'warning',
  Forbidden: 'warning',
  NotFound: 'warning',
  Rejected: 'error',
};

/** States that pass on their own (the source is down or slow for now): worth a retry without reloading the page. */
const transient: ReadonlySet<SourceStateName> = new Set<SourceStateName>(['Unavailable', 'TokenUnavailable']);

export function SourceState({ result, systemName, onRetry }: { result: SourceResult<unknown>; systemName?: string; onRetry?: () => void }) {
  const { t } = useTranslation();
  if (result.state === 'Ok') return null;
  const system = systemName ?? result.system;
  return (
    <Alert
      role="status"
      type={severity[result.state]}
      showIcon
      message={t(`state.${result.state}`, { system, request: result.request ?? '' })}
      description={result.code ? t('error.generic', { code: result.code }) : undefined}
      action={
        onRetry && transient.has(result.state) ? (
          <Button size="small" onClick={onRetry}>
            {t('app.retry')}
          </Button>
        ) : result.adminUrl ? (
          <Button size="small" href={result.adminUrl} target="_blank" rel="noreferrer">
            {t('state.openProductAdmin', { system })}
          </Button>
        ) : undefined
      }
    />
  );
}
