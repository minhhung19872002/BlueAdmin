import { useState } from 'react';
import { Select } from 'antd';
import { useTranslation } from 'react-i18next';
import { useGroups } from '../api/groups';
import { pickerText } from './Loaded';

/** Several groups, searched at BlueID while typing; the name goes along so the list reads without asking again. */
export function GroupsSelect(props: { id?: string; 'aria-label'?: string; value?: { value: string; label: string }[]; onChange?: (v: { value: string; label: string }[]) => void }) {
  const { t } = useTranslation();
  const [search, setSearch] = useState('');
  const found = useGroups('', search, null);
  const list = found.data?.groups.ok ? (found.data.groups.value ?? []) : [];
  return (
    <Select
      className="ba-full"
      {...props}
      mode="multiple"
      labelInValue
      maxCount={20}
      showSearch={{ filterOption: false, onSearch: setSearch }}
      loading={found.isFetching}
      options={list.map((g) => ({ value: g.id, label: g.displayName }))}
      notFoundContent={pickerText(t, found, found.data?.groups.ok ?? true)}
    />
  );
}
