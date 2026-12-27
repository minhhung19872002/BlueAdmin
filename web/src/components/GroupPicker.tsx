import { useState } from 'react';
import { Select } from 'antd';
import { useTranslation } from 'react-i18next';
import { useGroups } from '../api/groups';
import { pickerText } from './Loaded';

/** Searches groups at BlueID while typing, with `roleAssignable` only those made to hold admin roles; those in `without` are not offered. `name`: of the chosen group, when it was chosen before this picker was shown. */
export function GroupPicker({ value, name, onChange, label, without, roleAssignable }: { value: string | undefined; name?: string; onChange: (id: string | undefined, name?: string) => void; label: string; without: string[]; roleAssignable?: boolean }) {
  const { t } = useTranslation();
  const [search, setSearch] = useState('');
  const found = useGroups('', search, null, false, roleAssignable);
  const list = found.data?.groups.ok ? (found.data.groups.value ?? []) : [];
  return (
    <Select
      showSearch
      allowClear
      className="ba-full"
      aria-label={label}
      placeholder={label}
      value={value}
      onChange={(id: string | undefined, o) => onChange(id, o && !Array.isArray(o) ? o.label : undefined)}
      labelRender={(l) => name ?? l.label ?? String(l.value)}
      onSearch={setSearch}
      filterOption={false}
      loading={found.isFetching}
      options={list.filter((g) => !without.includes(g.id)).map((g) => ({ value: g.id, label: g.mail ? `${g.displayName} (${g.mail})` : g.displayName }))}
      notFoundContent={pickerText(t, found, found.data?.groups.ok)}
    />
  );
}
