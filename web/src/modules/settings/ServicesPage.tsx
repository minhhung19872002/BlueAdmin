import { Spin, Table, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router-dom';
import { can, type Me } from '../../api/me';
import { usePatchSettings, useProductSettings, useServices } from '../../api/products';
import { DescriptorForm } from '../../components/DescriptorForm';
import { NotYetProvided } from '../../components/NotYetProvided';
import { SourceState } from '../../components/SourceState';
import { ErrorView } from '../../components/Pages';
import { missingInSettings } from '../../lib/contractFeatures';
import { OrgSettingsHeader } from './OrgSettingsHeader';

/** Settings → Services (spec 6.7): each product's org settings drawn from its descriptors (contract 9). */
export function ServicesPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { product } = useParams();
  const services = useServices();
  if (product) return <ProductSettingsView key={product} me={me} product={product} />;
  if (services.isError) return <ErrorView error={services.error} onRetry={() => void services.refetch()} />;
  return (
    <div className="ba-page">
      <OrgSettingsHeader page="services" />
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('settings.tabServices')}>
        <Table
          rowKey="key"
          size="middle"
          pagination={false}
          loading={services.isPending}
          dataSource={[
            // Groups belong to no product: their settings are BlueID's and BlueAdmin's (docs/11 M-218).
            ...(can(me, 'GroupsRead') ? [{ key: '', name: t('groupPolicy.groups'), adminCenterUrl: null }] : []),
            ...(services.data ?? []),
          ]}
          columns={[
            { title: t('settings.list.name'), render: (_, s) => <Link to={s.key ? `/settings/services/${encodeURIComponent(s.key)}` : '/groups/policies'}>{s.name}</Link> },
            { title: t('settings.list.description'), render: (_, s) =>
                s.key ? (
                  <Typography.Text type="secondary">{t('settings.desc.service', { name: s.name })}</Typography.Text>
                ) : (
                  <>
                    <Typography.Text type="secondary">{t('settings.desc.groups')}</Typography.Text>
                    <div>
                      <Link to="/settings/security?setting=guests">{t('settings.desc.groupGuests')}</Link>
                    </div>
                  </>
                ),
            },
            {
              title: t('nav.admincenters'),
              render: (_, s) =>
                s.adminCenterUrl && (
                  <a href={s.adminCenterUrl} target="_blank" rel="noopener noreferrer">
                    {t('state.openProductAdmin', { system: s.name })}
                  </a>
                ),
            },
          ]}
        />
      </div>
    </div>
  );
}

function ProductSettingsView({ me, product }: { me: Me; product: string }) {
  const settings = useProductSettings(product);
  const patch = usePatchSettings(product);
  if (settings.isPending) return <Spin />;
  if (settings.isError) return <ErrorView error={settings.error} onRetry={() => void settings.refetch()} />;
  const d = settings.data;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {d.name}
      </Typography.Title>
      {d.settings.ok && d.settings.value ? (
        <>
        <DescriptorForm keepAs={`settings:${product}`} doc={d.settings.value} canEdit={d.canEdit} locale={me.locale} timeZone={me.timeZone} onSave={(values, etag) => patch.mutateAsync({ values, etag })} />
        <NotYetProvided system={d.name} features={missingInSettings(product, d.settings.value.fields)} />
        </>
      ) : (
        <SourceState result={d.settings} systemName={d.name} onRetry={() => void settings.refetch()} />
      )}
    </div>
  );
}
