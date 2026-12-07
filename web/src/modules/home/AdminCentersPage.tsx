import { Card, Col, Empty, Row, Space, Spin, Typography } from 'antd';
import { ExportOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useAdminCenters } from '../../api/insights';
import { ErrorView } from '../../components/Pages';
import { SourceState } from '../../components/SourceState';

/** Specialist admin centers (spec 6.11): only those the admin has a role in (each product decides, contract 12). */
export function AdminCentersPage() {
  const { t } = useTranslation();
  const centers = useAdminCenters();
  if (centers.isPending) return <Spin />;
  if (centers.isError) return <ErrorView error={centers.error} onRetry={() => void centers.refetch()} />;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.admincenters')}
      </Typography.Title>
      <Typography.Paragraph type="secondary">{t('adminCenters.help')}</Typography.Paragraph>
      {centers.data.length === 0 && <Empty description={t('adminCenters.none')} />}
      <Row gutter={[16, 16]}>
        {centers.data.map((c) => (
          <Col key={c.system} xs={24} md={12} xl={8}>
            <Card title={<h2 className="ba-card-title">{c.name}</h2>}>
              {!c.source.ok && <SourceState result={c.source} systemName={c.name} onRetry={() => void centers.refetch()} />}
              <Space orientation="vertical">
                {c.links.map((l) => (
                  <Typography.Link key={l.key} href={l.url} target="_blank" rel="noopener noreferrer">
                    {l.label ?? t(`adminCenters.link.${l.key}`, { defaultValue: l.key })} <ExportOutlined aria-hidden="true" />
                  </Typography.Link>
                ))}
              </Space>
            </Card>
          </Col>
        ))}
      </Row>
    </div>
  );
}
