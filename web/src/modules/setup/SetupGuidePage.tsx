import { Alert, App, Button, Input, List, Progress, Segmented, Space, Tag, Typography } from 'antd';
import { DownloadOutlined, StarFilled, StarOutlined } from '@ant-design/icons';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router-dom';
import { useSetupGuide } from '../../api/billing';
import { useMe, useSavePrefs } from '../../api/me';
import { errorText } from '../../components/Gated';
import { ErrorView } from '../../components/Pages';
import { downloadCsv } from '../../lib/csv';
import { fold } from '../../lib/settingsSearch';

type Show = 'all' | 'todo' | 'done' | 'favorites';

const groups = ['start', 'security', 'organization'] as const;

const stateColor: Record<string, string> = { Done: 'success', Todo: 'processing', Blocked: 'default', Optional: 'default' };

/** Setup guide computed live from the sources (spec 6.6). */
export function SetupGuidePage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const guide = useSetupGuide();
  const me = useMe();
  const save = useSavePrefs();
  const { message } = App.useApp();
  const [show, setShow] = useState<Show>('all');
  const [search, setSearch] = useState('');
  if (guide.isError) return <ErrorView error={guide.error} onRetry={() => void guide.refetch()} />;
  const d = guide.data;
  const favorites = me.data?.prefs.favoriteSetupSteps ?? [];
  const toggleFavorite = (key: string) => {
    if (!me.data) return;
    // The server keeps the preferences as one whole: a second star clicked while the first is on its way builds on that one.
    const prefs = save.isPending ? save.variables : me.data.prefs;
    const next = prefs.favoriteSetupSteps.includes(key) ? prefs.favoriteSetupSteps.filter((f) => f !== key) : [...prefs.favoriteSetupSteps, key];
    save.mutateAsync({ ...prefs, favoriteSetupSteps: next }).catch((e: unknown) => void message.error(errorText(t, e)));
  };
  // A step whose source did not answer has that source's state: named as everywhere else.
  const stateName = (s: { key: string; state: string }) =>
    t([`setup.state.${s.state}`, `state.${s.state}`], { system: t(s.key === 'migrateMail' ? 'systems.MAIL' : 'systems.ID'), defaultValue: s.state });
  const words = fold(search).split(/\s+/).filter(Boolean);
  const steps = (d?.steps ?? []).filter((s) => {
    if (show === 'todo' && s.state === 'Done') return false;
    if (show === 'done' && s.state !== 'Done') return false;
    if (show === 'favorites' && !favorites.includes(s.key)) return false;
    const text = fold(`${t(`setup.step.${s.key}.title`)} ${t(`setup.step.${s.key}.help`, { detail: s.detail ?? '' })}`);
    return words.every((w) => text.includes(w));
  });
  // docs/11 M-244: export the progress of every step (not only the filtered ones) for a spreadsheet.
  const exportProgress = () =>
    downloadCsv(t('setup.export.file'), [
      [t('setup.export.step'), t('setup.export.state'), t('setup.export.detail')],
      ...(d?.steps ?? []).map((s) => [t(`setup.step.${s.key}.title`), stateName(s), t(`setup.step.${s.key}.help`, { detail: s.detail ?? '' })]),
    ]);
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.setup.guide')}
      </Typography.Title>
      {d && <Progress aria-label={t('setup.progress', { done: d.done, total: d.total })} percent={Math.round((d.done / Math.max(d.total, 1)) * 100)} format={() => t('setup.progress', { done: d.done, total: d.total })} />}
        <Segmented<Show>
          className="ba-gap ba-pivot"
          aria-label={t('setup.filter.label')}
          value={show}
          onChange={setShow}
          options={(['all', 'todo', 'done', 'favorites'] as const).map((v) => ({ value: v, label: t(`setup.filter.${v}`) }))}
        />
      <div className="ba-command-row">
      <Space wrap className="ba-toolbar ba-commands">
        <Button icon={<DownloadOutlined />} disabled={!d} onClick={exportProgress}>
          {t('setup.export.button')}
        </Button>
      </Space>
        <Input.Search
          className="ba-search-inline"
          allowClear
          placeholder={t('setup.filter.search')}
          aria-label={t('setup.filter.search')}
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          onSearch={setSearch}
        />
      </div>
      {/* One list per group; one empty list while loading or when nothing matches. */}
      {(steps.length === 0 ? groups.slice(0, 1) : groups.filter((g) => steps.some((s) => (s.group ?? 'start') === g))).map((g) => (
      <List
        key={g}
        header={
          steps.length > 0 && (
            <Typography.Title level={2} className="ba-h3">
              {t(`setup.group.${g}`)}
            </Typography.Title>
          )
        }
        loading={guide.isFetching}
        className="ba-gap"
        bordered
        locale={{ emptyText: t(show === 'favorites' && favorites.length === 0 ? 'setup.filter.noFavorites' : 'setup.filter.none') }}
        dataSource={steps.filter((s) => (s.group ?? 'start') === g)}
        renderItem={(s) => {
          const external = !!s.url && /^https?:/.test(s.url);
          const favorite = favorites.includes(s.key);
          const star = (
            <Button
              key="favorite"
              type="text"
              aria-pressed={favorite}
              aria-label={t('setup.favorite', { step: t(`setup.step.${s.key}.title`) })}
              icon={favorite ? <StarFilled /> : <StarOutlined />}
              onClick={() => toggleFavorite(s.key)}
            />
          );
          return (
            <List.Item
              actions={
                [
                  star,
                  // Kept when there is nothing to open, so that the columns line up.
                  <span key="go" className="ba-setup-go">
                    {s.url && s.state !== 'Done' && (external ? (
                      <Typography.Link href={s.url} target="_blank" rel="noopener noreferrer">
                        {t('setup.open')}
                      </Typography.Link>
                    ) : (
                      <Button type="link" className="ba-link-cell" onClick={() => navigate(s.url!)}>
                        {t('setup.open')}
                      </Button>
                    ))}
                  </span>,
                ]
              }
            >
              <List.Item.Meta
                title={t(`setup.step.${s.key}.title`)}
                description={
                  <>
                    {t(`setup.step.${s.key}.help`, { detail: s.detail ?? '' })}
                    {s.request && <Alert className="ba-gap" type="info" showIcon title={t('state.AwaitingBlueId', { request: s.request, system: t('systems.ID') })} />}
                  </>
                }
              />
              <span className="ba-setup-state">
                <Tag color={stateColor[s.state] ?? 'warning'}>{stateName(s)}</Tag>
              </span>
            </List.Item>
          );
        }}
      />
      ))}
    </div>
  );
}
