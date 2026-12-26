import { Rate, Table, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { useAdminFeedbackList, type AdminFeedbackItem } from '../../api/feedbackAdmin';
import { Loaded } from '../../components/Loaded';
import { formatDateTime } from '../../lib/format';
import { useTenantNames } from './Tenants';

/** Operators read what admins sent with "Give feedback" (docs/11 M-018); who sent it shows only when they allowed contact. */
export function AdminFeedbackPage({ me }: { me: Me }) {
  const { t, i18n } = useTranslation();
  const q = useAdminFeedbackList();
  const d = q.data;
  const { nameOf } = useTenantNames();
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.operator.feedback')}
      </Typography.Title>
      <Loaded query={q}>
      {d && (
        <Typography.Paragraph>
          {t('operator.feedback.summary', {
            count: d.total,
            average: d.averageRating === null ? '—' : d.averageRating.toLocaleString(i18n.language, { maximumFractionDigits: 1 }),
          })}
        </Typography.Paragraph>
      )}
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('nav.operator.feedback')}>
        <Table<AdminFeedbackItem>
          rowKey="id"
          size="small"
          loading={q.isFetching}
          dataSource={d?.items ?? []}
          pagination={{ pageSize: 50, hideOnSinglePage: true }}
          locale={{ emptyText: t('operator.feedback.none') }}
          columns={[
            { title: t('operator.feedback.col.when'), dataIndex: 'createdAt', render: (v: string) => formatDateTime(v, me.locale, me.timeZone) },
            { title: t('operator.feedback.col.tenant'), dataIndex: 'tenantId', render: (v: string | null) => (v ? nameOf(v) : '') },
            {
              title: t('operator.feedback.col.rating'),
              dataIndex: 'rating',
              render: (v: number | null) => (v === null ? '' : <Rate disabled value={v} aria-label={t('operator.feedback.stars', { count: v })} />),
            },
            { title: t('operator.feedback.col.text'), dataIndex: 'text', render: (v: string) => <span className="ba-pre">{v}</span> },
            { title: t('operator.feedback.col.page'), dataIndex: 'page' },
            {
              title: t('operator.feedback.col.contact'),
              key: 'contact',
              render: (_, r) => (r.contactAllowed ? [r.contactName, r.contactEmail].filter(Boolean).join(' · ') : t('operator.feedback.noContact')),
            },
          ]}
        />
      </div>
      </Loaded>
    </div>
  );
}
