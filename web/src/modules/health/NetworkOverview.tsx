import { useState } from 'react';
import { Alert, Button, Card, Col, Row, Segmented, Statistic, Table, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useNetworkQuality, type NetworkLocation, type NetworkUse, type OfficeQuality } from '../../api/network';
import type { Me } from '../../api/me';
import { ErrorView } from '../../components/Pages';
import { formatDate, formatNumber } from '../../lib/format';
import { goodShare, sessionGrade } from '../../lib/networkQuality';

const color = { good: 'success', fair: 'warning', poor: 'error' } as const;

export function GradeTag({ sessions, poorSessions }: { sessions: number; poorSessions: number }) {
  const { t } = useTranslation();
  const grade = sessionGrade(sessions, poorSessions);
  return grade ? <Tag color={color[grade]}>{t(`network.test.grade.${grade}`)}</Tag> : <>{t('network.quality.noSessions')}</>;
}

/** Network connectivity › Overview (docs/11 M-291): how calls and meetings went, per office, and the address ranges no office owns. */
export function NetworkOverview({ me, offices, canEdit, onOpen, onAdd }: {
  me: Me;
  offices: NetworkLocation[] | undefined;
  canEdit: boolean;
  onOpen: (id: string) => void;
  onAdd: (network: string) => void;
}) {
  const { t } = useTranslation();
  const [period, setPeriod] = useState('D30');
  const q = useNetworkQuality(period, offices);
  const d = q.data;
  const n = (v: number) => formatNumber(v, me.locale);
  const share = (x: { sessions: number; poorSessions: number }) => {
    const good = goodShare(x.sessions, x.poorSessions);
    return good === null ? '—' : `${n(good)}%`;
  };
  const worst = [...(d?.offices ?? [])].sort((a, b) => (goodShare(a.sessions, a.poorSessions) ?? 101) - (goodShare(b.sessions, b.poorSessions) ?? 101));
  return (
    <section aria-label={t('network.overview')}>
      <Segmented
        className="ba-gap"
        aria-label={t('network.quality.period')}
        value={period}
        onChange={(v) => setPeriod(String(v))}
        options={[
          { value: 'D7', label: t('feedback.days', { count: 7 }) },
          { value: 'D30', label: t('feedback.days', { count: 30 }) },
        ]}
      />
      {q.isError && <ErrorView error={q.error} onRetry={() => void q.refetch()} />}
      {d && d.sources.length > 0 && (
        <Alert type="warning" showIcon className="ba-gap" title={t('network.quality.failed', { products: d.sources.map((s) => t(`systems.${s.system}`)).join(', ') })} />
      )}
      {d && d.products.length === 0 && d.sources.length === 0 && <Alert type="info" showIcon className="ba-gap" title={t('network.quality.nobody')} />}
      <Row gutter={[16, 16]}>
        <Col xs={24} lg={8}>
          <Card title={<h2 className="ba-card-title">{t('network.quality.title')}</h2>} loading={q.isPending}>
            {d && (
              <>
                <Statistic title={t('network.quality.good')} value={share(d)} />
                <Typography.Paragraph>{t('network.quality.total', { sessions: n(d.sessions), poor: n(d.poorSessions) })}</Typography.Paragraph>
                {d.products.length > 0 && <Typography.Paragraph type="secondary">{t('network.quality.measuredBy', { products: d.products.join(', ') })}</Typography.Paragraph>}
                <Typography.Paragraph type="secondary">{t('network.quality.unknown', { sessions: n(d.unknown.sessions) })}</Typography.Paragraph>
              </>
            )}
          </Card>
        </Col>
        <Col xs={24} lg={16}>
          <Card title={<h2 className="ba-card-title">{t('network.quality.byOffice')}</h2>} loading={q.isPending}>
            <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('network.quality.byOffice')}>
              <Table<OfficeQuality>
                size="small"
                rowKey="id"
                dataSource={worst}
                pagination={{ pageSize: 10, hideOnSinglePage: true, showSizeChanger: false }}
                locale={{ emptyText: t('network.none') }}
                columns={[
                  {
                    title: t('network.quality.office'),
                    dataIndex: 'name',
                    render: (v: string, r) => (
                      <Button type="link" className="ba-link-cell" onClick={() => onOpen(r.id)}>
                        {v}
                      </Button>
                    ),
                  },
                  { title: t('network.quality.sessions'), dataIndex: 'sessions', render: n },
                  { title: t('network.quality.good'), key: 'good', render: (_, r) => share(r) },
                  { title: t('network.quality.grade'), key: 'grade', render: (_, r) => <GradeTag {...r} /> },
                ]}
              />
            </div>
          </Card>
        </Col>
        {d && d.networks.length > 0 && (
          <Col xs={24}>
            <Card title={<h2 className="ba-card-title">{t('network.quality.noOffice')}</h2>}>
              <Typography.Paragraph type="secondary">{t('network.quality.noOfficeHelp')}</Typography.Paragraph>
              <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('network.quality.noOffice')}>
                <Table<NetworkUse>
                  size="small"
                  rowKey="network"
                  dataSource={d.networks}
                  pagination={{ pageSize: 10, hideOnSinglePage: true, showSizeChanger: false }}
                  columns={[
                    { title: t('network.quality.range'), dataIndex: 'network' },
                    { title: t('network.quality.sessions'), dataIndex: 'sessions', render: n },
                    { title: t('network.quality.good'), key: 'good', render: (_, r) => share(r) },
                    ...(canEdit
                      ? [
                          {
                            title: t('network.quality.action'),
                            key: 'add',
                            render: (_: unknown, r: NetworkUse) => (
                              <Button size="small" aria-label={t('network.quality.addNamed', { network: r.network })} onClick={() => onAdd(r.network)}>
                                {t('network.quality.add')}
                              </Button>
                            ),
                          },
                        ]
                      : []),
                  ]}
                />
              </div>
            </Card>
          </Col>
        )}
      </Row>
    </section>
  );
}

/** An office's own quality by day (docs/11 M-293), in the pane of the office. */
export function OfficeDays({ me, id, offices }: { me: Me; id: string; offices: NetworkLocation[] }) {
  const { t } = useTranslation();
  const q = useNetworkQuality('D30', offices);
  const office = q.data?.offices.find((o) => o.id === id);
  const n = (v: number) => formatNumber(v, me.locale);
  return (
    <section aria-label={t('network.quality.last30')}>
      <Typography.Title level={3} className="ba-h3">
        {t('network.quality.last30')}
      </Typography.Title>
      {q.isError && <ErrorView error={q.error} onRetry={() => void q.refetch()} />}
      {office && (
        <Typography.Paragraph>
          <GradeTag {...office} /> {office.sessions > 0 && t('network.quality.total', { sessions: n(office.sessions), poor: n(office.poorSessions) })}
        </Typography.Paragraph>
      )}
      {office && office.days.length > 0 && (
        <div className="ba-table-scroll ba-gap" tabIndex={0} role="region" aria-label={t('network.quality.byDay')}>
          <Table
            size="small"
            rowKey="date"
            dataSource={office.days}
            pagination={{ pageSize: 7, hideOnSinglePage: true, showSizeChanger: false }}
            columns={[
              { title: t('orgMessages.day'), dataIndex: 'date', render: (v: string) => formatDate(`${v}T00:00:00Z`, me.locale, 'UTC') },
              { title: t('network.quality.sessions'), dataIndex: 'sessions', render: n },
              { title: t('network.quality.poor'), dataIndex: 'poorSessions', render: n },
            ]}
          />
        </div>
      )}
    </section>
  );
}
