import { Empty, Space, Spin, Table, Typography } from 'antd';
import { ExportOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useAdminCenters, type AdminCenter } from '../../api/insights';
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
      {centers.data.length > 0 && (
        <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('nav.admincenters')}>
          <Table<AdminCenter>
            rowKey="system"
            pagination={false}
            dataSource={centers.data}
            columns={[
              { title: t('settings.list.name'), dataIndex: 'name', render: (v: string) => <Typography.Text strong>{v}</Typography.Text> },
              { title: t('settings.list.description'), key: 'about', render: (_, c) => t(`adminCenters.about.${c.system}`, { defaultValue: '' }) },
              {
                title: t('adminCenters.open'),
                key: 'links',
                render: (_, c) => (
                  <Space orientation="vertical" size={4}>
                    {!c.source.ok && <SourceState result={c.source} systemName={c.name} onRetry={() => void centers.refetch()} />}
                    {c.links.map((l) => (
                      <Typography.Link key={l.key} href={l.url} target="_blank" rel="noopener noreferrer">
                        {l.label ?? t(`adminCenters.link.${l.key}`, { defaultValue: l.key })} <ExportOutlined aria-hidden="true" />
                      </Typography.Link>
                    ))}
                  </Space>
                ),
              },
            ]}
          />
        </div>
      )}
    </div>
  );
}
