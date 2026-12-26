import { Typography } from 'antd';
import { useTranslation } from 'react-i18next';

/** The parts of a page the product does not have yet, by name (lib/contractFeatures). */
export function NotYetProvided({ system, features }: { system: string; features: string[] }) {
  const { t } = useTranslation();
  if (features.length === 0) return null;
  return <Typography.Text type="secondary">{t('state.notYet', { system, features: features.map((f) => t(`state.feature.${f}`)).join(', ') })}</Typography.Text>;
}
