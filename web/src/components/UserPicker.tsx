import { useState } from 'react';
import { Select } from 'antd';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { http } from '../api/client';
import type { UserList } from '../api/users';
import { pickerText } from './Loaded';

export interface UserOption {
  value: string;
  label: string;
}

/** Searches users at BlueID while typing (prefix search, contract 8.2); single or multiple. */
export function UserPicker(props: {
  value?: string | string[];
  onChange: (id: string | undefined) => void;
  onChangeMany?: (ids: string[]) => void;
  label: string;
  multiple?: boolean;
  disabled?: boolean;
  initialOptions?: UserOption[];
  /** Names of people already chosen (shown on their tags only, never listed again). */
  labels?: UserOption[];
  /** The chosen people with their names, for a summary elsewhere. */
  onChangeOptions?: (options: UserOption[]) => void;
}) {
  const { t } = useTranslation();
  const [search, setSearch] = useState('');
  // Names of everyone seen so far: chosen people keep their label after the next search.
  const [known, setKnown] = useState<Record<string, string>>({});
  const found = useQuery({
    queryKey: ['user-picker', search],
    queryFn: ({ signal }) => http.get<UserList>(`/api/users?view=active&top=20&search=${encodeURIComponent(search)}`, signal),
    enabled: search.length >= 2,
  });
  const fresh = (found.data?.users.value ?? []).map((u) => ({ value: u.id, label: `${u.displayName} (${u.userPrincipalName})` }));
  // Several people: the chosen ones are not in the list, because Enter, or Tab on the way out, on the first option would take them out again.
  const chosen = Array.isArray(props.value) ? props.value : [];
  const options: UserOption[] = props.multiple
    ? fresh.filter((o) => !chosen.includes(o.value))
    : [...(props.initialOptions ?? []).map((o) => ({ ...o, label: known[o.value] ?? o.label })), ...fresh].filter((o, i, all) => all.findIndex((x) => x.value === o.value) === i);
  const named = [...(props.labels ?? []), ...(props.initialOptions ?? [])];
  return (
    <Select
      showSearch
      allowClear
      mode={props.multiple ? 'multiple' : undefined}
      className="ba-full"
      aria-label={props.label}
      placeholder={t('users.search')}
      value={props.value}
      disabled={props.disabled}
      filterOption={false}
      labelRender={(l) => known[String(l.value)] ?? named.find((o) => o.value === l.value)?.label ?? l.label ?? String(l.value)}
      onSearch={setSearch}
      onChange={(v: string | string[] | undefined) => {
        const labels = { ...Object.fromEntries(named.map((o) => [o.value, o.label])), ...known, ...Object.fromEntries(options.map((o) => [o.value, o.label])) };
        setKnown(labels);
        if (Array.isArray(v)) {
          // Ant Design empties the box after a choice without calling onSearch.
          setSearch('');
          props.onChangeMany?.(v);
          props.onChangeOptions?.(v.map((id) => ({ value: id, label: labels[id] ?? id })));
        } else {
          props.onChange(v);
          props.onChangeOptions?.(v ? [{ value: v, label: labels[v] ?? v }] : []);
        }
      }}
      loading={found.isFetching}
      // After a choice the list closes until something is typed again.
      notFoundContent={search.length < 2 && chosen.length > 0 ? null : search.length < 2 ? t('common.typeToSearch') : pickerText(t, found, found.data?.users.ok)}
      options={options}
    />
  );
}
