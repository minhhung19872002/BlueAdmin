import { Select } from 'antd';
import { useTranslation } from 'react-i18next';
import { useOverview } from '../../api/service';

/** Organizations by name for the operator's lists; an id BlueID does not name (deleted, or its list is not available) stays an id. */
export function useTenantNames(): { nameOf: (id: string) => string; options: { value: string; label: string }[] } {
  const tenants = useOverview().data?.tenants?.value ?? [];
  return {
    nameOf: (id) => tenants.find((x) => x.id === id)?.name ?? id,
    options: tenants.map((x) => ({ value: x.id, label: `${x.name} (${x.slug})` })),
  };
}

/** Organizations of a post or incident: chosen by name; an id can still be typed when the list does not have it. */
export function TenantPicker({ id, value, onChange }: { id?: string; value?: string[]; onChange?: (ids: string[]) => void }) {
  const { t } = useTranslation();
  const { options } = useTenantNames();
  return <Select id={id} aria-label={t('operator.col.tenants')} mode="tags" tokenSeparators={[',', ' ']} optionFilterProp="label" value={value} onChange={onChange} options={options} notFoundContent={t('common.noResults')} />;
}

export function TenantList({ ids }: { ids: string[] | null | undefined }) {
  const { t } = useTranslation();
  const { nameOf } = useTenantNames();
  return <>{ids?.length ? ids.map(nameOf).join(', ') : t('operator.allTenants')}</>;
}
