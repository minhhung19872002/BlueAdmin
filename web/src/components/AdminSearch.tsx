import { useMemo, useState } from 'react';
import { AutoComplete, Input } from 'antd';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router-dom';
import type { Me, NavItem } from '../api/me';
import { useAdminSearch } from '../api/insights';
import { pickerText } from './Loaded';

const fold = (s: string) => s.normalize('NFD').replace(/\p{Diacritic}/gu, '').replace(/đ/g, 'd').replace(/Đ/g, 'D').toLowerCase().trim();

function flatten(items: NavItem[]): NavItem[] {
  return items.flatMap((n) => (n.children.length > 0 ? flatten(n.children) : [n]));
}

/** Admin search (spec 6.1): pages of the admin's own navigation, users, groups, domains, help articles and quick commands ("reset password for …"). */
export function AdminSearch({ me }: { me: Me }) {
  const { t, i18n } = useTranslation();
  const navigate = useNavigate();
  const [text, setText] = useState('');
  const typed = text.normalize('NFC').trim();

  // A command prefix in either language turns the rest of the text into the user to act on.
  const command = useMemo(() => {
    const folded = fold(text);
    for (const lng of ['en', 'vi']) {
      const prefixes = i18n.getFixedT(lng)('search.prefix.resetPassword').split('|').map(fold).sort((a, b) => b.length - a.length);
      const hit = prefixes.find((p) => folded.startsWith(`${p} `));
      if (hit) return { kind: 'resetPassword', rest: typed.slice(hit.length).trim() };
    }
    return null;
  }, [text, typed, i18n]);
  const term = command ? command.rest : typed;
  const search = useAdminSearch(term);

  const pages = useMemo(() => {
    const q = fold(term);
    if (q.length < 2) return [];
    return flatten(me.navigation)
      .map((n) => ({ n, label: t(`nav.${n.key}`) }))
      .filter((x) => fold(x.label).includes(q))
      .slice(0, 5);
  }, [term, me.navigation, t]);

  const users = search.data?.users?.value ?? [];
  const groups = search.data?.groups?.value ?? [];
  const domains = search.data?.domains?.value ?? [];
  const articles = search.data?.articles ?? [];
  const answered = [search.data?.users, search.data?.groups, search.data?.domains].every((s) => !s || s.ok);
  const options = (command
    ? [
        {
          label: t('search.commands'),
          options: users.map((u) => ({ value: u.path, label: t('search.cmd.resetPassword', { name: `${u.title} (${u.subtitle ?? ''})` }) })),
        },
      ]
    : [
        { label: t('search.pages'), options: pages.map((p) => ({ value: p.n.path, label: p.label })) },
        { label: t('search.users'), options: users.map((u) => ({ value: u.path, label: `${u.title}${u.subtitle ? ` · ${u.subtitle}` : ''}` })) },
        { label: t('search.groups'), options: groups.map((g) => ({ value: g.path, label: `${g.title}${g.subtitle ? ` · ${g.subtitle}` : ''}` })) },
        { label: t('search.domains'), options: domains.map((d) => ({ value: d.path, label: d.title })) },
        { label: t('search.articles'), options: articles.map((a) => ({ value: a.path, label: a.title })) },
      ]
  ).filter((g) => g.options.length > 0);

  return (
    <AutoComplete
      className="ba-search-top"
      value={text}
      options={options}
      onChange={setText}
      onSelect={(v: string) => {
        setText('');
        navigate(v);
      }}
      notFoundContent={term.length >= 2 && !search.isFetching ? pickerText(t, search, answered) : null}
    >
      <Input.Search data-ba-search placeholder={t('top.search')} aria-label={t('top.search')} allowClear loading={search.isFetching} />
    </AutoComplete>
  );
}
