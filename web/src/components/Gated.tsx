import type { TFunction } from 'i18next';
import type { ReactNode } from 'react';
import { Button, Tooltip, type ButtonProps } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Capability } from '../api/users';

/**
 * A button for an action that may wait for BlueID: disabled with "Waiting for BlueID (B-xx)" instead of hidden, so the admin
 * sees the feature exists (spec principle 6). Without permission it is not shown.
 */
export function GatedButton({ capability, children, ...props }: { capability?: Capability; children: ReactNode } & ButtonProps) {
  const { t } = useTranslation();
  if (capability && !capability.available && !capability.awaitingRequest) return null;
  if (capability?.awaitingRequest) {
    return (
      <Tooltip title={t('state.AwaitingBlueId', { request: capability.awaitingRequest })}>
        <Button {...props} disabled aria-disabled>
          {children}
        </Button>
      </Tooltip>
    );
  }
  return <Button {...props}>{children}</Button>;
}

export function errorText(t: TFunction, error: unknown): string {
  const e = error as { code?: string; field?: string } | null;
  const code = e?.code ?? 'network_error';
  if (code === 'awaiting_blueid') return t('state.AwaitingBlueId', { request: e?.field ?? '' });
  return t(`error.${code}`, { defaultValue: t('error.generic', { code }) });
}
