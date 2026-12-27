import type { TFunction } from 'i18next';

/** Details that hold codes of the services, one or several of them. */
const SERVICES = new Set(['service', 'services', 'product', 'missing']);

/** The name of a detail of an audit entry; one without a name is shown as it was recorded. */
export const detailLabel = (t: TFunction, key: string) => t(`audit.detail.${key}`, { defaultValue: key });

/** Its value: yes or no and the names of the services in words, anything else as it was recorded. */
export function detailValue(t: TFunction, key: string, value: string) {
  if (value === 'true') return t('common.yes');
  if (value === 'false') return t('common.no');
  if (!SERVICES.has(key)) return value;
  return value
    .split(/[\s,]+/)
    .filter(Boolean)
    .map((s) => t(`systems.${s}`, { defaultValue: s }))
    .join(', ');
}
