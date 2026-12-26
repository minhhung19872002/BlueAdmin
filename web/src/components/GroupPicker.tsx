import { useState } from 'react';
import { Select } from 'antd';
import { useTranslation } from 'react-i18next';
import { useGroups } from '../api/groups';
import { pickerText } from './Loaded';

/** Searches groups at BlueID while typing; those in `without` are not offered. */
export function GroupPicker({ value, onChange, label, without }: { value: string | undefined; onChange: (id: string | undefined) => void; label: string; without: string[] }) {
  const { t } = useTranslation();
  const [search, setSearch] = useState('');
  const found = useGroups('', search, null);
  const list = found.data?.groups.ok ? (found.data.groups.value ?? []) : [];
  return (
    <Select
      showSearch
      allowClear
      className="ba-full"
      aria-label={label}
      placeholder={label}
      value={value}
      onChange={onChange}
      onSearch={setSearch}
      filterOption={false}
      loading={found.isFetching}
      options={list.filter((g) => !without.includes(g.id)).map((g) => ({ value: g.id, label: g.mail ? `${g.displayName} (${g.mail})` : g.displayName }))}
      notFoundContent={pickerText(t, found, found.data?.groups.ok)}
    />
  );
}
