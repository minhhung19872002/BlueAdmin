import { App, Button, Empty, Space, Spin, Switch, Table, Tag, Typography } from 'antd';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { useSavePrefs, type Me } from '../../api/me';
import { recText, useHomeSummary, type Recommendation } from '../../api/insights';
import { ErrorView } from '../../components/Pages';
import { SourceState } from '../../components/SourceState';
import { errorText } from '../../components/Gated';

const severityColor: Record<string, string> = { CRITICAL: 'error', WARNING: 'warning', INFO: 'processing' };

/** Recommended actions (spec 6.1/6.9): merged from every product's summary; dismissing is per admin and can be undone. */
export function RecommendationsPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const summary = useHomeSummary(true);
  const savePrefs = useSavePrefs();
  const [showDismissed, setShowDismissed] = useState(false);

  const setDismissed = (r: Recommendation, dismissed: boolean) => {
    const current = new Set(me.prefs.dismissedActions);
    if (dismissed) current.add(r.id);
    else current.delete(r.id);
    savePrefs.mutate(
      { ...me.prefs, dismissedActions: [...current] },
      { onSuccess: () => void summary.refetch(), onError: (e) => void message.error(errorText(t, e)) },
    );
  };

  if (summary.isPending) return <Spin />;
  if (summary.isError) return <ErrorView error={summary.error} onRetry={() => void summary.refetch()} />;
  const items = summary.data.recommendations.filter((r) => showDismissed || !r.dismissed);
  const failed = summary.data.products.filter((p) => !p.metrics.ok);
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.recommendations')}
      </Typography.Title>
      <Space className="ba-toolbar">
        <Switch checked={showDismissed} onChange={setShowDismissed} aria-label={t('recommended.showDismissed')} />
        <Typography.Text>{t('recommended.showDismissed')}</Typography.Text>
      </Space>
      <Space orientation="vertical" className="ba-full">
        {failed.map((p) => (
          <SourceState key={p.product} result={p.metrics} systemName={p.name} onRetry={() => void summary.refetch()} />
        ))}
        {!summary.data.blueIdRecommendations.ok && <SourceState result={summary.data.blueIdRecommendations} systemName={t('systems.ID')} onRetry={() => void summary.refetch()} />}
      </Space>
      {items.length === 0 ? (
        <Empty description={t('recommended.none')} />
      ) : (
        <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('nav.recommendations')}>
          <Table<Recommendation>
            rowKey="id"
            pagination={false}
            dataSource={items}
            columns={[
              {
                title: t('recommended.col.action'),
                key: 'action',
                render: (_, r) => {
                  const { title, description } = recText(t, r);
                  return (
                    <Space orientation="vertical" size={0}>
                      {r.path ? <Link to={r.path}>{title}</Link> : <Typography.Text strong>{title}</Typography.Text>}
                      {description && <Typography.Text type="secondary">{description}</Typography.Text>}
                    </Space>
                  );
                },
              },
              { title: t('recommended.col.service'), dataIndex: 'productName' },
              {
                title: t('recommended.col.importance'),
                key: 'severity',
                render: (_, r) => (
                  <Space wrap size={4}>
                    <Tag color={severityColor[r.severity]}>{t(`recommended.severity.${r.severity}`)}</Tag>
                    {/* BlueID's actions say their number in words, and for multifactor it is a percentage. */}
                    {r.product !== 'ID' && r.count !== null && r.count > 1 && <Tag>{t('recommended.affected', { count: r.count })}</Tag>}
                    {r.dismissed && <Tag>{t('recommended.dismissed')}</Tag>}
                  </Space>
                ),
              },
              {
                title: t('billing.col.actions'),
                key: 'actions',
                render: (_, r) => (
                  <Space wrap>
                    <Button size="small" loading={savePrefs.isPending} onClick={() => setDismissed(r, !r.dismissed)}>
                      {r.dismissed ? t('recommended.restore') : t('recommended.dismiss')}
                    </Button>
                    {r.url && (
                      <Typography.Link href={r.url} target="_blank" rel="noopener noreferrer">
                        {t('recommended.openIn', { system: r.productName })}
                      </Typography.Link>
                    )}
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
