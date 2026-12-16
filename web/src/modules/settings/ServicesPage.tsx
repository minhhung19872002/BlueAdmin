import { Button, Card, Col, Input, List, Row, Space, Spin, Typography } from 'antd';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import type { Me } from '../../api/me';
import { usePatchSettings, useProductSettings, useServices } from '../../api/products';
import { DescriptorForm } from '../../components/DescriptorForm';
import { SourceState } from '../../components/SourceState';
import { ErrorView } from '../../components/Pages';
import { searchSettings, type SettingEntry } from '../../lib/settingsSearch';

/** Settings → Services (spec 6.7): each product's org settings drawn from its descriptors (contract 9). */
export function ServicesPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { product } = useParams();
  const services = useServices();
  const [query, setQuery] = useState('');
  const entries = useMemo<SettingEntry[]>(() => {
    const at = (section: string, path: string, keys: string[]) => keys.map((k) => ({ label: t(k), section: t(section), path }));
    return [
      ...(services.data ?? []).map((s) => ({ label: s.name, section: t('nav.settings.services'), path: `/settings/services/${encodeURIComponent(s.key)}` })),
      ...at('nav.settings.security', '/settings/security', [
        'nav.settings.security',
        'settings.security.passwordPolicy',
        'settings.security.defaultMfa',
        'settings.security.tokenPolicy',
        'settings.security.selfServiceReset',
        'settings.security.guests.title',
        'settings.security.profileFields.title',
        'settings.security.idle.title',
      ]),
      ...at('nav.settings.profile', '/settings/profile', [
        'nav.settings.profile',
        'settings.profile.organization',
        'settings.profile.helpdesk',
        'settings.profile.branding',
        'settings.profile.tiles',
        'settings.profile.reportPrivacy',
        'settings.profile.adoptionScore',
        'settings.sender.title',
      ]),
      ...at('nav.settings.apps', '/settings/apps', ['nav.settings.apps', 'apps.external.title', 'apps.consent.title']),
      ...at('nav.settings.crossTenant', '/settings/cross-tenant', ['nav.settings.crossTenant']),
      ...at('top.api', '/api-access', ['top.api']),
    ];
  }, [services.data, t]);
  const hits = searchSettings(entries, query);
  if (product) return <ProductSettingsView me={me} product={product} />;
  if (services.isError) return <ErrorView error={services.error} onRetry={() => void services.refetch()} />;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.settings.services')}
      </Typography.Title>
      <Input.Search
        className="ba-search-inline ba-gap"
        allowClear
        placeholder={t('settings.search.placeholder')}
        aria-label={t('settings.search.placeholder')}
        value={query}
        onChange={(e) => setQuery(e.target.value)}
        onSearch={setQuery}
      />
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
      {services.isPending && <Spin />}
      <Row gutter={[16, 16]}>
        {(services.data ?? []).map((s) => (
          <Col key={s.key} xs={24} md={12} xl={8}>
            <Card title={s.name}>
              <Space wrap>
                <Button type="primary" onClick={() => navigate(`/settings/services/${encodeURIComponent(s.key)}`)}>
                  {t('settings.open')}
                </Button>
                {s.adminCenterUrl && (
                  <Button href={s.adminCenterUrl} target="_blank" rel="noopener noreferrer">
                    {t('state.openProductAdmin', { system: s.name })}
                  </Button>
                )}
              </Space>
            </Card>
          </Col>
        ))}
      </Row>
    </div>
  );
}

function ProductSettingsView({ me, product }: { me: Me; product: string }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const settings = useProductSettings(product);
  const patch = usePatchSettings(product);
  if (settings.isPending) return <Spin />;
  if (settings.isError) return <ErrorView error={settings.error} onRetry={() => void settings.refetch()} />;
  const d = settings.data;
  return (
    <div className="ba-page">
      <Button type="link" className="ba-link-cell" onClick={() => navigate('/settings/services')}>
        {t('common.back')}
      </Button>
      <Typography.Title level={1} className="ba-h1">
        {d.name}
      </Typography.Title>
      {d.settings.ok && d.settings.value ? (
        <DescriptorForm doc={d.settings.value} canEdit={d.canEdit} locale={me.locale} timeZone={me.timeZone} onSave={(values, etag) => patch.mutateAsync({ values, etag })} />
      ) : (
        <SourceState result={d.settings} systemName={d.name} onRetry={() => void settings.refetch()} />
      )}
    </div>
  );
}
