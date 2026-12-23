import { App, Button, Checkbox, Drawer, List, Modal, Segmented, Space, Spin, Switch, Table, Tag, Timeline, Typography } from 'antd';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import { can, type Me } from '../../api/me';
import { ReportIssueButton, ReportedIssues } from './ReportIssue';
import { useDigestPrefs, useHealth, useIncident, useSaveDigestPrefs, useWatchIncident, type Incident, type ServiceHealth } from '../../api/service';
import { ErrorView } from '../../components/Pages';
import { errorText } from '../../components/Gated';
import { formatDateTime } from '../../lib/format';
import { serviceName, statusColor } from './healthFormat';

/** Service health (spec 6.8): one row per service, open incidents and 30-day history, incident emails. */
export function HealthPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { id } = useParams();
  const health = useHealth();
  const prefs = useDigestPrefs();
  const [customizing, setCustomizing] = useState(false);
  if (health.isError) return <ErrorView error={health.error} onRetry={() => void health.refetch()} />;
  const d = health.data;
  // M-279: the services this admin chose to see (empty = all); incidents follow the same choice.
  const chosen = prefs.data?.healthServices ?? [];
  const shows = (service: string) => chosen.length === 0 || chosen.includes(service);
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
      <div className="ba-command-row">
      <Space wrap className="ba-toolbar ba-commands">
        <IncidentEmailSwitch />
        {d && prefs.data && <Button onClick={() => setCustomizing(true)}>{t('health.customize.button')}</Button>}
        {can(me, 'SupportWrite') && <ReportIssueButton me={me} />}
      </Space>
      </div>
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
                    dataSource={d.services.filter((s) => shows(s.service))}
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
                  {chosen.length > 0 && (
                    <Typography.Text type="secondary">{t('health.customize.showing', { count: chosen.length, total: d.services.length })}</Typography.Text>
                  )}
                  {incidentList(d.open.filter((i) => shows(i.service)))}
                </Space>
              ),
            },
            { key: 'history', label: t('health.history'), children: incidentList(d.history.filter((i) => shows(i.service))) },
            ...(can(me, 'SupportRead') ? [{ key: 'reported', label: t('health.report.tab'), children: <ReportedIssues me={me} /> }] : []),
          ]}
        />
      )}
      {id && <IncidentDrawer me={me} id={id} onClose={() => navigate('/health')} />}
      {customizing && d && <CustomizeHealth services={d.services} onClose={() => setCustomizing(false)} />}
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
          <div className="ba-command-row">
            <Space className="ba-commands">
              <WatchIncidentButton id={i.id} />
            </Space>
          </div>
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

/** Customize (docs/11 M-279): the services shown here and sent in incident emails, kept for this admin. */
function CustomizeHealth({ services, onClose }: { services: ServiceHealth[]; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const prefs = useDigestPrefs();
  const save = useSaveDigestPrefs();
  const p = prefs.data;
  const [value, setValue] = useState<string[]>(p && p.healthServices.length > 0 ? p.healthServices : services.map((s) => s.service));
  const ok = () => {
    if (!p) return;
    const all = value.length === services.length;
    save
      .mutateAsync({ frequency: p.frequency, services: p.services, extraEmails: p.extraEmails, incidentEmails: p.incidentEmails, healthServices: all ? [] : value })
      .then(() => {
        void message.success(t('common.saved'));
        onClose();
      })
      .catch((e: unknown) => void message.error(errorText(t, e)));
  };
  return (
    <Modal open title={t('health.customize.title')} onCancel={onClose} onOk={ok} okText={t('common.save')} okButtonProps={{ disabled: value.length === 0 }} confirmLoading={save.isPending}>
      <Typography.Paragraph type="secondary">{t('health.customize.help')}</Typography.Paragraph>
      <Checkbox.Group
        className="ba-vertical"
        value={value}
        onChange={(v) => setValue(v as string[])}
        options={services.map((s) => ({ value: s.service, label: serviceName(t, s) }))}
      />
    </Modal>
  );
}

/** "Email me about updates" on one incident (docs/11 M-280), even when incident emails are off. */
function WatchIncidentButton({ id }: { id: string }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const prefs = useDigestPrefs();
  const watch = useWatchIncident();
  const p = prefs.data;
  if (!p) return null;
  const watching = p.watchedIncidents.includes(id);
  return (
    <Button
      disabled={!p.emailEnabled || !p.email}
      loading={watch.isPending}
      onClick={() =>
        watch
          .mutateAsync({ id, watch: !watching })
          .then(() => void message.success(t(watching ? 'health.watch.stopped' : 'health.watch.started')))
          .catch((e: unknown) => void message.error(errorText(t, e)))
      }
    >
      {t(watching ? 'health.watch.stop' : 'health.watch.start')}
    </Button>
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
      <Segmented className="ba-pivot" value={current?.key} onChange={(v) => setActive(String(v))} options={items.map((i) => ({ value: i.key, label: i.label }))} />
      {current?.children}
    </Space>
  );
}
