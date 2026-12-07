import { App, Drawer, List, Segmented, Space, Spin, Switch, Table, Tag, Timeline, Typography } from 'antd';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import { can, type Me } from '../../api/me';
import { ReportIssueButton, ReportedIssues } from './ReportIssue';
import { useDigestPrefs, useHealth, useIncident, useSaveDigestPrefs, type Incident, type ServiceHealth } from '../../api/service';
import { ErrorView } from '../../components/Pages';
import { errorText } from '../../components/Gated';
import { formatDateTime } from '../../lib/format';

export const statusColor: Record<string, string> = { Operational: 'success', Advisory: 'processing', Degraded: 'warning', Interrupted: 'error' };

export function serviceName(t: (k: string) => string, s: { service: string; name?: string | null }) {
  return s.name ?? t(`systems.${s.service}`);
}

/** Service health (spec 6.8): one row per service, open incidents and 30-day history, incident emails. */
export function HealthPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { id } = useParams();
  const health = useHealth();
  if (health.isError) return <ErrorView error={health.error} onRetry={() => void health.refetch()} />;
  const d = health.data;
  const incidentList = (items: Incident[]) => (
    <List
      bordered
      dataSource={items}
      locale={{ emptyText: t('health.noIncidents') }}
      renderItem={(i) => (
        <List.Item onClick={() => navigate(`/health/incidents/${i.id}`)} className="ba-clickable">
          <List.Item.Meta
            title={
              <Typography.Link onClick={() => navigate(`/health/incidents/${i.id}`)}>
                {i.title}
              </Typography.Link>
            }
            description={`${serviceName(t, { service: i.service, name: d?.services.find((s) => s.service === i.service)?.name })} · ${formatDateTime(i.lastUpdatedAt, me.locale, me.timeZone)}`}
          />
          <Space>
            {i.autoDetected && <Tag>{t('health.autoDetected')}</Tag>}
            <Tag color={i.classification === 'Advisory' ? 'processing' : 'warning'}>{t(`health.classification.${i.classification}`)}</Tag>
            <Tag>{t(`health.incidentStatus.${i.status}`)}</Tag>
          </Space>
        </List.Item>
      )}
    />
  );
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.health.service')}
      </Typography.Title>
      <Space wrap className="ba-toolbar">
        <IncidentEmailSwitch />
        {can(me, 'SupportWrite') && <ReportIssueButton me={me} />}
      </Space>
      {health.isPending && <Spin />}
      {d && (
        <HealthTabs
          items={[
            {
              key: 'overview',
              label: t('health.overview'),
              children: (
                <Space orientation="vertical" className="ba-full" size="large">
                  <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('health.overview')}>
                  <Table<ServiceHealth>
                    rowKey="service"
                    pagination={false}
                    dataSource={d.services}
                    columns={[
                      { title: t('health.col.service'), key: 'name', render: (_, r) => serviceName(t, r) },
                      { title: t('health.col.status'), dataIndex: 'status', render: (v: string) => <Tag color={statusColor[v] ?? 'default'}>{t(`health.status.${v}`)}</Tag> },
                      { title: t('health.col.incidents'), dataIndex: 'openIncidents' },
                      {
                        title: t('health.col.checks'),
                        key: 'components',
                        render: (_, r) =>
                          r.components.length === 0 ? (
                            <Typography.Text type="secondary">{t('health.noChecks')}</Typography.Text>
                          ) : (
                            <Space wrap>
                              {r.components
                                .filter((c) => !c.key.startsWith('_'))
                                .map((c) => (
                                  <Tag key={c.key} color={statusColor[c.status] ?? 'default'}>
                                    {c.label ?? t(`health.component.${c.key}`, { defaultValue: c.key })}
                                  </Tag>
                                ))}
                              {r.components.some((c) => c.key === '_reachability' && c.status !== 'Operational') && <Tag color="error">{t('health.unreachable')}</Tag>}
                            </Space>
                          ),
                      },
                    ]}
                  />
                  </div>
                  <Typography.Title level={2} className="ba-h3">
                    {t('health.open')}
                  </Typography.Title>
                  {incidentList(d.open)}
                </Space>
              ),
            },
            { key: 'history', label: t('health.history'), children: incidentList(d.history) },
            ...(can(me, 'SupportRead') ? [{ key: 'reported', label: t('health.report.tab'), children: <ReportedIssues me={me} /> }] : []),
          ]}
        />
      )}
      {id && <IncidentDrawer me={me} id={id} onClose={() => navigate('/health')} />}
    </div>
  );
}

function IncidentDrawer({ me, id, onClose }: { me: Me; id: string; onClose: () => void }) {
  const { t } = useTranslation();
  const incident = useIncident(id);
  const i = incident.data;
  return (
    <Drawer open size={640} onClose={onClose} title={i?.title ?? t('app.loading')}>
      {incident.isPending && <Spin />}
      {incident.isError && <ErrorView error={incident.error} />}
      {i && (
        <Space orientation="vertical" className="ba-full">
          <Space wrap>
            <Tag>{t(`health.incidentStatus.${i.status}`)}</Tag>
            <Tag>{t(`health.classification.${i.classification}`)}</Tag>
            {i.autoDetected && <Tag>{t('health.autoDetected')}</Tag>}
          </Space>
          <Typography.Text>
            {t('health.started', { at: formatDateTime(i.startAt, me.locale, me.timeZone) })}
            {i.endAt && ` · ${t('health.ended', { at: formatDateTime(i.endAt, me.locale, me.timeZone) })}`}
          </Typography.Text>
          <Typography.Title level={3} className="ba-h3">
            {t('health.impact')}
          </Typography.Title>
          <Typography.Paragraph className="ba-pre">{i.impact}</Typography.Paragraph>
          <Typography.Title level={3} className="ba-h3">
            {t('health.updates')}
          </Typography.Title>
          <Timeline
            items={i.updates.map((u) => ({
              children: (
                <>
                  <Typography.Text strong>
                    {formatDateTime(u.at, me.locale, me.timeZone)} · {t(`health.incidentStatus.${u.status}`)}
                  </Typography.Text>
                  <Typography.Paragraph className="ba-pre">{u.text}</Typography.Paragraph>
                </>
              ),
            }))}
          />
        </Space>
      )}
    </Drawer>
  );
}

function IncidentEmailSwitch() {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const prefs = useDigestPrefs();
  const save = useSaveDigestPrefs();
  const p = prefs.data;
  if (!p) return null;
  return (
    <Space className="ba-toolbar">
      <Switch
        checked={p.incidentEmails}
        disabled={!p.emailEnabled || !p.email}
        loading={save.isPending}
        aria-label={t('health.emailMe')}
        onChange={(v) =>
          save.mutateAsync({ frequency: p.frequency, services: p.services, extraEmails: p.extraEmails, incidentEmails: v }).catch((e: unknown) => void message.error(errorText(t, e)))
        }
      />
      <Typography.Text>{p.email ? t('health.emailMeAt', { email: p.email }) : t('health.emailMe')}</Typography.Text>
    </Space>
  );
}

/** Tabs as a segmented control: antd Tabs add an overflow button at 375 px that breaks the tab list's ARIA (axe). */
function HealthTabs({ items }: { items: { key: string; label: string; children: ReactNode }[] }) {
  const [active, setActive] = useState(items[0]?.key ?? '');
  const current = items.find((i) => i.key === active) ?? items[0];
  return (
    <Space orientation="vertical" className="ba-full" size="middle">
      <Segmented value={current?.key} onChange={(v) => setActive(String(v))} options={items.map((i) => ({ value: i.key, label: i.label }))} />
      {current?.children}
    </Space>
  );
}
