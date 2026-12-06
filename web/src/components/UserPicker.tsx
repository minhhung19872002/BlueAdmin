import { useState } from 'react';
import { Select } from 'antd';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { http } from '../api/client';
import type { UserList } from '../api/users';

/** Searches users at BlueID while typing (prefix search, contract 8.2). */
export function UserPicker({ value, onChange, label }: { value?: string; onChange: (id: string | undefined) => void; label: string }) {
  const { t } = useTranslation();
  const [search, setSearch] = useState('');
  const found = useQuery({
    queryKey: ['user-picker', search],
    queryFn: ({ signal }) => http.get<UserList>(`/api/users?view=active&top=20&search=${encodeURIComponent(search)}`, signal),
    enabled: search.length >= 2,
  });
  return (
    <Select
      showSearch
      allowClear
      className="ba-full"
      aria-label={label}
      placeholder={t('users.search')}
      value={value}
      filterOption={false}
      onSearch={setSearch}
      onChange={(v: string | undefined) => onChange(v)}
      loading={found.isFetching}
      notFoundContent={search.length < 2 ? t('common.typeToSearch') : t('common.noResults')}
      options={(found.data?.users.value ?? []).map((u) => ({ value: u.id, label: `${u.displayName} (${u.userPrincipalName})` }))}
    />
  );
}
