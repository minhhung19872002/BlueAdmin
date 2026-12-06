import { Card, Space, Spin, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { usePatchSettings, useSecuritySettings, type ProductSettings } from '../../api/products';
import { DescriptorForm } from '../../components/DescriptorForm';
import { SourceState } from '../../components/SourceState';
import { ErrorView } from '../../components/Pages';

/** Security and privacy (spec 6.7): BlueID policies plus every product's settings tagged "security" (contract 9). */
export function SecurityPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const security = useSecuritySettings();
  if (security.isPending) return <Spin />;
  if (security.isError) return <ErrorView error={security.error} onRetry={() => void security.refetch()} />;
  const d = security.data;
  const blueId = [
    ['passwordPolicy', d.passwordPolicy],
    ['defaultMfa', d.defaultMfa],
    ['selfServiceReset', d.selfServiceReset],
    ['tokenPolicy', d.tokenPolicy],
  ] as const;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.settings.security')}
      </Typography.Title>
      <Space direction="vertical" className="ba-full" size="large">
        <Card title={t('systems.ID')}>
          <Space direction="vertical" className="ba-full">
            {blueId.map(([key, source]) => (
              <div key={key} className="ba-vertical">
                <Typography.Text strong>{t(`settings.security.${key}`)}</Typography.Text>
                {source.ok ? <Typography.Text code>{JSON.stringify(source.value)}</Typography.Text> : <SourceState result={source} systemName={t('systems.ID')} onRetry={() => void security.refetch()} />}
              </div>
            ))}
          </Space>
        </Card>
        {d.products.map((p) => (
          <ProductSecurityCard key={p.product} me={me} p={p} onRetry={() => void security.refetch()} />
        ))}
      </Space>
    </div>
  );
}

function ProductSecurityCard({ me, p, onRetry }: { me: Me; p: ProductSettings; onRetry: () => void }) {
  const patch = usePatchSettings(p.product);
  return (
    <Card title={p.name}>
      {p.settings.ok && p.settings.value ? (
        <DescriptorForm doc={p.settings.value} canEdit={p.canEdit} locale={me.locale} timeZone={me.timeZone} onSave={(values, etag) => patch.mutateAsync({ values, etag })} />
      ) : (
        <SourceState result={p.settings} systemName={p.name} onRetry={onRetry} />
      )}
    </Card>
  );
}
