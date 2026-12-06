import { useState } from 'react';
import { Select } from 'antd';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { http } from '../api/client';
import type { UserList } from '../api/users';

interface Option {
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
  initialOptions?: Option[];
}) {
  const { t } = useTranslation();
  const [search, setSearch] = useState('');
  const found = useQuery({
    queryKey: ['user-picker', search],
    queryFn: ({ signal }) => http.get<UserList>(`/api/users?view=active&top=20&search=${encodeURIComponent(search)}`, signal),
    enabled: search.length >= 2,
  });
  const options: Option[] = [
    ...(props.initialOptions ?? []),
    ...(found.data?.users.value ?? []).map((u) => ({ value: u.id, label: `${u.displayName} (${u.userPrincipalName})` })),
  ].filter((o, i, all) => all.findIndex((x) => x.value === o.value) === i);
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
      onSearch={setSearch}
      onChange={(v: string | string[] | undefined) => {
        if (Array.isArray(v)) props.onChangeMany?.(v);
        else props.onChange(v);
      }}
      loading={found.isFetching}
      notFoundContent={search.length < 2 ? t('common.typeToSearch') : t('common.noResults')}
      options={options}
    />
  );
}
