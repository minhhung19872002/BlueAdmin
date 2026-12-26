import { Button, Grid, Steps, Typography } from 'antd';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

/**
 * A wizard of the Microsoft 365 admin center: the steps in a list at the side, the page of the step beside it with its own title
 * and a line of help. On a phone the list becomes one line, "Step 2 of 5".
 */
export function WizardFrame({ steps, current, title, help, children }: { steps: string[]; current: number; title?: string; help?: string; children: ReactNode }) {
  const { t } = useTranslation();
  const side = Grid.useBreakpoint().md ?? true;
  return (
    <div className={side ? 'ba-wizard' : undefined}>
      {side ? (
        <Steps orientation="vertical" size="small" current={current} items={steps.map((s) => ({ title: s }))} className="ba-wizard-steps" />
      ) : (
        <Typography.Text type="secondary">{t('wizard.stepOf', { step: current + 1, total: steps.length, name: steps[current] })}</Typography.Text>
      )}
      <div className="ba-wizard-page">
        {title && (
          <Typography.Title level={3} className="ba-h2">
            {title}
          </Typography.Title>
        )}
        {help && <Typography.Paragraph>{help}</Typography.Paragraph>}
        {children}
      </div>
    </div>
  );
}

/** The buttons under a wizard's page: Back and Next (`children`) at the start, Cancel at the end. */
export function WizardFooter({ onBack, onCancel, busy, children }: { onBack?: () => void; onCancel?: () => void; busy?: boolean; children: ReactNode }) {
  const { t } = useTranslation();
  return (
    <div className="ba-wizard-footer">
      {onBack && (
        <Button disabled={busy} onClick={onBack}>
          {t('common.back')}
        </Button>
      )}
      {children}
      {onCancel && (
        <Button type="text" className="ba-wizard-cancel" disabled={busy} onClick={onCancel}>
          {t('home.cancel')}
        </Button>
      )}
    </div>
  );
}
