import { Checkbox, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import type { ServicePlan } from '../api/billing';

/** Apps inside a license, each with its own check box (docs/11 M-060, M-084, M-167; BlueID contract 1.54). Nothing for a license without any. */
export function ServicePlans({
  name,
  plans,
  off,
  disabled,
  onChange,
}: {
  /** The license they belong to, for the name of the group. */
  name: string;
  plans: ServicePlan[] | null | undefined;
  /** Ids turned off. */
  off: string[];
  disabled?: boolean;
  onChange: (off: string[]) => void;
}) {
  const { t } = useTranslation();
  if (!plans?.length) return null;
  const label = t('billing.apps.of', { name });
  return (
    <div role="group" aria-label={label}>
      <Typography.Text type="secondary">{t('billing.apps.on', { on: plans.filter((p) => !off.includes(p.id)).length, count: plans.length })}</Typography.Text>
      <Checkbox.Group
        className="ba-vertical"
        disabled={disabled}
        value={plans.filter((p) => !off.includes(p.id)).map((p) => p.id)}
        onChange={(on) => onChange(plans.filter((p) => !on.includes(p.id)).map((p) => p.id))}
        options={plans.map((p) => ({ value: p.id, label: p.name }))}
      />
    </div>
  );
}
