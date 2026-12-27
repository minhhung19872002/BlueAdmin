import { Button, Card, Input, List, Typography } from 'antd';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router-dom';
import { useServices } from '../../api/products';
import { FittingTabs } from '../../components/FittingTabs';
import { searchSettings, type SettingEntry } from '../../lib/settingsSearch';

const PAGES = ['services', 'security', 'profile'] as const;

/** The head of the three Org settings pages, one page to the admin: its title, a tab for each list, and one search over every setting. */
export function OrgSettingsHeader({ page }: { page: (typeof PAGES)[number] }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const services = useServices();
  const [query, setQuery] = useState('');
  const entries = useMemo<SettingEntry[]>(() => {
    const at = (section: string, path: string, keys: [string, string?][]) =>
      keys.map(([k, setting]) => ({ label: t(k), section: t(section), path: setting ? `${path}?setting=${setting}` : path }));
    return [
      ...(services.data ?? []).map((s) => ({ label: s.name, section: t('nav.settings.services'), path: `/settings/services/${encodeURIComponent(s.key)}` })),
      ...at('groupPolicy.groups', '/groups/policies', [['nav.groups.policies'], ['groupPolicy.naming'], ['groupPolicy.expiration'], ['groupPolicy.ownerless.title']]),
      ...at('nav.settings.security', '/settings/security', [
        ['nav.settings.security'],
        ['settings.security.passwordPolicy', 'passwordPolicy'],
        ['settings.security.defaultMfa', 'defaultMfa'],
        ['settings.security.tokenPolicy', 'tokenPolicy'],
        ['settings.security.selfServiceReset', 'selfServiceReset'],
        ['settings.security.guests.title', 'guests'],
        ['settings.security.profileFields.title', 'profileFields'],
        ['profileCard.title', 'profileCard'],
        ['settings.security.idle.title', 'idle'],
        ['supportAccess.title', 'supportAccess'],
      ]),
      ...at('nav.settings.profile', '/settings/profile', [
        ['nav.settings.profile'],
        ['settings.profile.organization', 'organization'],
        ['settings.profile.helpdesk', 'organization'],
        ['settings.profile.branding', 'branding'],
        ['themes.title', 'themes'],
        ['settings.profile.tiles', 'tiles'],
        ['settings.profile.reportPrivacy', 'reportPrivacy'],
        ['settings.profile.adoptionScore', 'adoptionScore'],
        ['settings.release.title', 'releaseTrack'],
        ['settings.sender.title', 'sender'],
      ]),
      ...at('nav.settings.apps', '/settings/apps', [['nav.settings.apps']]),
      ...at('nav.settings.apps', '/settings/apps?tab=catalog', [['apps.catalog.title']]),
      ...at('nav.settings.apps', '/settings/apps?tab=external', [['apps.external.title'], ['apps.consent.title'], ['apps.blocked.title']]),
      ...at('nav.settings.apps', '/settings/apps?tab=requests', [['apps.requests.title']]),
      ...at('nav.settings.addins', '/settings/addins', [['nav.settings.addins']]),
      ...at('nav.settings.crossTenant', '/settings/cross-tenant', [['nav.settings.crossTenant']]),
      ...at('nav.settings.partners', '/settings/partners', [['nav.settings.partners']]),
      ...at('top.api', '/api-access', [['top.api']]),
    ];
  }, [services.data, t]);
  const hits = searchSettings(entries, query);
  return (
    <>
      <Typography.Title
        level={1}
        className="ba-h1"
        data-title={page === 'services' ? undefined : t('app.pageTitle', { page: t(`nav.settings.${page}`), app: t('nav.settings.services') })}
      >
        {t('nav.settings.services')}
      </Typography.Title>
      <FittingTabs
        label={t('nav.settings')}
        activeKey={page}
        onChange={(k) => navigate(`/settings/${k}`)}
        items={PAGES.map((k) => ({ key: k, label: t(k === 'services' ? 'settings.tabServices' : `nav.settings.${k}`) }))}
      />
      <div className="ba-command-row ba-command-end">
        <Input.Search
          className="ba-search-inline"
          allowClear
          placeholder={t('settings.search.placeholder')}
          aria-label={t('settings.search.placeholder')}
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          onSearch={setQuery}
        />
      </div>
      {query.trim() && (
        <Card size="small" className="ba-gap" title={<h2 className="ba-card-title">{t('settings.search.results', { count: hits.length })}</h2>}>
          <List
            dataSource={hits}
            locale={{ emptyText: t('settings.search.none') }}
            renderItem={(e) => (
              <List.Item>
                <Button type="link" className="ba-link-cell" onClick={() => navigate(e.path)}>
                  {e.label}
                </Button>
                {e.label !== e.section && <Typography.Text type="secondary">{e.section}</Typography.Text>}
              </List.Item>
            )}
          />
        </Card>
      )}
    </>
  );
}
