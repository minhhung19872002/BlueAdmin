import { Button, Card, Col, Row, Space, Spin, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import type { Me } from '../../api/me';
import { usePatchSettings, useProductSettings, useServices } from '../../api/products';
import { DescriptorForm } from '../../components/DescriptorForm';
import { SourceState } from '../../components/SourceState';
import { ErrorView } from '../../components/Pages';

/** Settings → Services (spec 6.7): each product's org settings drawn from its descriptors (contract 9). */
export function ServicesPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { product } = useParams();
  const services = useServices();
  if (product) return <ProductSettingsView me={me} product={product} />;
  if (services.isError) return <ErrorView error={services.error} onRetry={() => void services.refetch()} />;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.settings.services')}
      </Typography.Title>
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
