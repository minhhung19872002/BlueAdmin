import { useState } from 'react';
import { Select } from 'antd';
import { useTranslation } from 'react-i18next';
import { useQueries } from '@tanstack/react-query';
import { ApiError, http } from '../../api/client';
import { useGroups, type GroupDetail } from '../../api/groups';
import { pickerText } from '../../components/Loaded';

/** The groups of a BlueID policy, which holds ids only (at most 20); a field of a Form.Item. */
export function GroupIdsSelect({ id, value, onChange, saved, label }: { id?: string; value?: string[]; onChange?: (ids: string[]) => void; saved: string[]; label: string }) {
  const { t } = useTranslation();
  const [search, setSearch] = useState('');
  const groups = useGroups('', search, null);
  const [known, setKnown] = useState<Record<string, string>>({});
  const found = groups.data?.groups.value ?? [];
  // Ask for the names of the saved groups as the group's own page does.
  const chosen = saved.slice(0, 20);
  const named = useQueries({
    queries: chosen.map((g) => ({ queryKey: ['group', g], queryFn: ({ signal }: { signal: AbortSignal }) => http.get<GroupDetail>(`/api/groups/${encodeURIComponent(g)}`, signal) })),
  });
  const nameOf = (g: string): string => {
    const name = known[g] ?? found.find((x) => x.id === g)?.displayName;
    if (name) return name;
    const q = named[chosen.indexOf(g)];
    if (q?.data) return q.data.group.displayName;
    if (q?.isPending) return t('app.loading');
    return q?.error instanceof ApiError && q.error.status === 404 ? t('error.group_not_found') : g;
  };
  return (
    <Select
      id={id}
      mode="multiple"
      showSearch
      aria-label={label}
      filterOption={false}
      onSearch={setSearch}
      value={value}
      onChange={(ids: string[]) => {
        setKnown((k) => ({ ...k, ...Object.fromEntries(found.filter((g) => ids.includes(g.id)).map((g) => [g.id, g.displayName])) }));
        onChange?.(ids);
      }}
      loading={groups.isFetching}
      notFoundContent={pickerText(t, groups, groups.data?.groups.ok)}
      // Chosen groups are named here, not added to the list: Enter on the first option would take one out again.
      labelRender={(l) => nameOf(String(l.value))}
      options={found.map((g) => ({ value: g.id, label: g.displayName }))}
    />
  );
}
