import { Button, Spin, Table, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router-dom';
import type { Me } from '../../api/me';
import { usePatchSettings, useProductSettings, useServices } from '../../api/products';
import { DescriptorForm } from '../../components/DescriptorForm';
import { SourceState } from '../../components/SourceState';
import { ErrorView } from '../../components/Pages';
import { OrgSettingsHeader } from './OrgSettingsHeader';

/** Settings → Services (spec 6.7): each product's org settings drawn from its descriptors (contract 9). */
export function ServicesPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { product } = useParams();
  const services = useServices();
  if (product) return <ProductSettingsView me={me} product={product} />;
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
          dataSource={services.data ?? []}
          columns={[
            { title: t('settings.list.name'), render: (_, s) => <Link to={`/settings/services/${encodeURIComponent(s.key)}`}>{s.name}</Link> },
            { title: t('settings.list.description'), render: (_, s) => <Typography.Text type="secondary">{t('settings.desc.service', { name: s.name })}</Typography.Text> },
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
