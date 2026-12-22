import { useState } from 'react';
import { Alert, Card, Descriptions, Segmented, Space, Spin, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import type { Me } from '../../api/me';
import { useUserUsage } from '../../api/insights';
import { ErrorView } from '../../components/Pages';
import { SourceState } from '../../components/SourceState';
import { cell } from '../reports/ReportsPage';

/** A person's usage across the products (docs/11 M-268): each product's per-person reports, this person's row only. */
export function UserUsageTab({ me, userId }: { me: Me; userId: string }) {
  const { t } = useTranslation();
  const [period, setPeriod] = useState('D30');
  const usage = useUserUsage(userId, period);
  const d = usage.data;
  return (
    <Space orientation="vertical" className="ba-full">
      <Segmented
        aria-label={t('reports.period')}
        value={period}
        onChange={(v) => setPeriod(String(v))}
        options={['D7', 'D30', 'D90', 'D180'].map((p) => ({ value: p, label: t(`reports.periods.${p}`) }))}
      />
      {usage.isPending && <Spin />}
      {usage.isError && <ErrorView error={usage.error} onRetry={() => void usage.refetch()} />}
      {d?.concealed && (
        <Alert type="info" showIcon title={t('users.usage.concealed')} action={<Link to="/settings/profile?setting=reportPrivacy">{t('reports.privacySetting')}</Link>} />
      )}
      {d &&
        !d.concealed &&
        d.products.map((p) =>
          !p.reports.ok ? (
            <SourceState key={p.product} result={p.reports} systemName={p.name} onRetry={() => void usage.refetch()} />
          ) : (p.reports.value ?? []).length === 0 ? null : (
            <Card key={p.product} size="small" title={<h3 className="ba-card-title">{t(`systems.${p.product}`, { defaultValue: p.name })}</h3>}>
              {(p.reports.value ?? []).map((r) => (
                <div key={r.name} className="ba-gap">
                  <Typography.Text strong>{r.titleKey ? t(r.titleKey, { defaultValue: r.title ?? r.name }) : (r.title ?? r.name)}</Typography.Text>
                  {r.row ? (
                    <Descriptions
                      size="small"
                      column={1}
                      items={r.columns.map((c) => ({
                        key: c.key,
                        label: c.labelKey ? t(c.labelKey, { defaultValue: c.label ?? c.key }) : (c.label ?? c.key),
                        children: cell(c, r.row?.[c.key], me, t),
                      }))}
                    />
                  ) : (
                    <Typography.Paragraph type="secondary">{t('users.usage.noRow')}</Typography.Paragraph>
                  )}
                </div>
              ))}
            </Card>
          ),
        )}
      {d && !d.concealed && d.products.every((p) => p.reports.ok && (p.reports.value ?? []).length === 0) && (
        <Typography.Paragraph type="secondary">{t('users.usage.none')}</Typography.Paragraph>
      )}
    </Space>
  );
}
