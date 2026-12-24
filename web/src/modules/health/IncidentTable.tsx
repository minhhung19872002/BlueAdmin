import { Button, Space, Table, Tag, Timeline, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import type { Incident } from '../../api/service';
import { Fact, Facts } from '../../components/Facts';
import { formatDateTime } from '../../lib/format';

/** Short issue ID, like the message IDs of the message center: the first 8 characters of the incident's id. */
const issueId = (id: string) => `SH${id.replace(/-/g, '').slice(0, 8).toUpperCase()}`;

/** Incidents and advisories, one row each, as on the Microsoft 365 "Service health" page; the title opens the details. */
export function IncidentTable({
  me,
  rows,
  loading,
  label,
  service,
  showTenants,
  onOpen,
}: {
  me: Me;
  rows: Incident[];
  loading?: boolean;
  label: string;
  service: (code: string) => string;
  showTenants?: boolean;
  onOpen: (i: Incident) => void;
}) {
  const { t } = useTranslation();
  return (
    <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={label}>
      <Table<Incident>
        rowKey="id"
        loading={loading}
        dataSource={rows}
        pagination={{ pageSize: 50, hideOnSinglePage: true }}
        locale={{ emptyText: t('health.noIncidents') }}
        columns={[
          {
            title: t('health.issueCol.title'),
            key: 'title',
            render: (_, r) => (
              <Button type="link" className="ba-link-cell" onClick={() => onOpen(r)}>
                {r.title}
              </Button>
            ),
          },
          { title: t('health.issueCol.id'), key: 'id', render: (_, r) => issueId(r.id) },
          { title: t('health.col.service'), dataIndex: 'service', render: (v: string) => service(v) },
          {
            title: t('health.issueCol.type'),
            key: 'classification',
            render: (_, r) => (
              <Space wrap size={4}>
                <Tag color={r.classification === 'Advisory' ? 'processing' : 'warning'}>{t(`health.classification.${r.classification}`)}</Tag>
                {r.autoDetected && <Tag>{t('health.autoDetected')}</Tag>}
              </Space>
            ),
          },
          { title: t('health.col.status'), dataIndex: 'status', render: (v: string) => t(`health.incidentStatus.${v}`) },
          ...(showTenants
            ? [{ title: t('operator.col.tenants'), dataIndex: 'affectedTenants', render: (v: string[] | null) => (v?.length ? v.join(', ') : t('operator.allTenants')) }]
            : []),
          { title: t('health.issueCol.updated'), dataIndex: 'lastUpdatedAt', render: (v: string) => formatDateTime(v, me.locale, me.timeZone) },
        ]}
      />
    </div>
  );
}

/** What an incident's panel says: facts, the user impact and every update. */
export function IncidentDetails({ me, incident: i, service, showTenants }: { me: Me; incident: Incident; service: string; showTenants?: boolean }) {
  const { t } = useTranslation();
  const at = (v: string) => formatDateTime(v, me.locale, me.timeZone);
  return (
    <>
      <Facts>
        <Fact label={t('health.issueCol.id')}>{issueId(i.id)}</Fact>
        <Fact label={t('health.col.service')}>{service}</Fact>
        <Fact label={t('health.col.status')}>{t(`health.incidentStatus.${i.status}`)}</Fact>
        <Fact label={t('health.issueCol.type')}>
          {t(`health.classification.${i.classification}`)}
          {i.autoDetected && ` · ${t('health.autoDetected')}`}
        </Fact>
        <Fact label={t('health.origin.label')}>{t(`health.origin.${i.origin}`)}</Fact>
        <Fact label={t('health.issueCol.updated')}>{at(i.lastUpdatedAt)}</Fact>
        <Fact label={t('health.issueCol.started')}>{at(i.startAt)}</Fact>
        {i.endAt && <Fact label={t('health.issueCol.ended')}>{at(i.endAt)}</Fact>}
        {showTenants && <Fact label={t('operator.col.tenants')}>{i.affectedTenants?.length ? i.affectedTenants.join(', ') : t('operator.allTenants')}</Fact>}
      </Facts>
      <Typography.Title level={3} className="ba-h3">
        {t('health.impact')}
      </Typography.Title>
      <Typography.Paragraph className="ba-pre">{i.impact}</Typography.Paragraph>
      {i.updates.length > 0 && (
        <Typography.Title level={3} className="ba-h3">
          {t('health.updates')}
        </Typography.Title>
      )}
      <Timeline
        items={i.updates.map((u) => ({
          children: (
            <>
              <Typography.Text strong>
                {at(u.at)} · {t(`health.incidentStatus.${u.status}`)}
              </Typography.Text>
              <Typography.Paragraph className="ba-pre">{u.text}</Typography.Paragraph>
            </>
          ),
        }))}
      />
    </>
  );
}
