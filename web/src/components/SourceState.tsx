import { useEffect, useRef } from 'react';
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

/** How long a product may take to know someone or a group just made at BlueID (it learns of them by an event or its next look). */
const settingUpMs = 5 * 60_000;
const askAgainMs = 5_000;

export const isSettingUp = (state: SourceStateName, createdAt?: string | null) =>
  state === 'NotFound' && !!createdAt && Date.now() - Date.parse(createdAt) < settingUpMs;

/** @param createdAt When what is asked about was made: until the product knows it, it is being set up, not missing. */
export function SourceState({ result, systemName, onRetry, createdAt }: { result: SourceResult<unknown>; systemName?: string; onRetry?: () => void; createdAt?: string | null }) {
  const { t } = useTranslation();
  const settingUp = isSettingUp(result.state, createdAt);
  const retry = useRef(onRetry);
  useEffect(() => {
    retry.current = onRetry;
  });
  useEffect(() => {
    if (!settingUp) return;
    const timer = setInterval(() => retry.current?.(), askAgainMs);
    return () => clearInterval(timer);
  }, [settingUp]);
  if (result.state === 'Ok') return null;
  const system = systemName ?? result.system;
  // Someone of a partner reaches BlueID only: nothing is wrong, and the product would not open for them either.
  if (result.code === 'partner_session') return <Alert role="status" type="info" showIcon title={t('error.partner_session')} />;
  if (settingUp) return <Alert role="status" type="info" showIcon title={t('state.settingUp', { system })} description={t('state.settingUpHint')} />;
  return (
    <Alert
      role="status"
      type={severity[result.state]}
      showIcon
      title={t(`state.${result.state}`, { system, request: result.request ?? '' })}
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
