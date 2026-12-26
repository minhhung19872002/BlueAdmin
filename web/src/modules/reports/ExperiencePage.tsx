import { useState } from 'react';
import { Alert, Segmented, Table, Typography } from 'antd';
import { Link } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { can, type Me } from '../../api/me';
import { useActiveUsers } from '../../api/insights';
import { useProductFeedback } from '../../api/feedback';
import { Loaded } from '../../components/Loaded';
import { experienceRows, type ExperienceRow } from './experience';

const periods = [
  { value: 'D7', days: 7 },
  { value: 'D30', days: 30 },
  { value: 'D90', days: 90 },
];

/** Experience insights (docs/11 M-012): use and feedback of each product side by side. */
export function ExperiencePage({ me }: { me: Me }) {
  const { t, i18n } = useTranslation();
  const [period, setPeriod] = useState('D30');
  const days = periods.find((p) => p.value === period)!.days;
  const canFeedback = can(me, 'FeedbackRead');
  const active = useActiveUsers(period);
  const feedback = useProductFeedback(days, null);
  const rows = experienceRows(active.data, canFeedback ? (feedback.data?.items ?? []) : []);
  // No answer from a product is not "no feedback"; a product with more than one page says at least how much there is.
  const known = (product: string) => !!feedback.data && !feedback.data.sources.some((s) => s.system === product && !s.ok);
  const count = (v: number, r: ExperienceRow) => (known(r.product) ? `${n(v)}${feedback.data?.cursors[r.product] ? '+' : ''}` : '—');
  const n = (v: number | null) => (v === null ? '—' : v.toLocaleString(i18n.language, { maximumFractionDigits: 1 }));
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.reports.experience')}
      </Typography.Title>
      <Typography.Paragraph type="secondary">{t('experience.intro')}</Typography.Paragraph>
      <Segmented
        className="ba-gap"
        aria-label={t('experience.period')}
        value={period}
        onChange={(v) => setPeriod(String(v))}
        options={periods.map((p) => ({ value: p.value, label: t('feedback.days', { count: p.days }) }))}
      />
      {!canFeedback && <Alert type="info" showIcon className="ba-gap" title={t('experience.noFeedbackRole')} />}
      {canFeedback && <Loaded query={feedback} />}
      <Loaded query={active}>
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('nav.reports.experience')}>
        <Table<ExperienceRow>
          rowKey="product"
          loading={active.isFetching || (canFeedback && feedback.isFetching)}
          dataSource={rows}
          pagination={false}
          columns={[
            { title: t('experience.col.product'), dataIndex: 'name' },
            { title: t('experience.col.active'), dataIndex: 'active', render: (v: number | null) => n(v) },
            {
              title: t('experience.col.change'),
              dataIndex: 'change',
              render: (v: number | null) => (v === null ? '—' : `${v > 0 ? '+' : ''}${n(v)}`),
            },
            ...(canFeedback
              ? [
                  { title: t('experience.col.feedback'), dataIndex: 'feedback', render: count },
                  { title: t('experience.col.rating'), dataIndex: 'averageRating', render: (v: number | null) => n(v) },
                  { title: t('experience.col.problems'), dataIndex: 'problems', render: count },
                ]
              : []),
          ]}
        />
      </div>
      </Loaded>
      <Typography.Paragraph className="ba-gap">
        <Link to="/reports">{t('experience.usageLink')}</Link>
        {canFeedback && (
          <>
            {' · '}
            <Link to="/health/feedback">{t('experience.feedbackLink')}</Link>
          </>
        )}
      </Typography.Paragraph>
    </div>
  );
}
