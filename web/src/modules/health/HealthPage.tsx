import { App, Button, Checkbox, Drawer, Modal, Segmented, Space, Spin, Switch, Table, Tag, Typography } from 'antd';
import { SettingOutlined } from '@ant-design/icons';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import { can, type Me } from '../../api/me';
import { ReportIssueButton, ReportedIssues } from './ReportIssue';
import { useDigestPrefs, useHealth, useIncident, useSaveDigestPrefs, useWatchIncident, type Incident, type ServiceHealth } from '../../api/service';
import { Loaded } from '../../components/Loaded';
import { ErrorView } from '../../components/Pages';
import { errorText } from '../../components/Gated';
import { serviceName, statusColor } from './healthFormat';
import { IncidentDetails, IncidentTable } from './IncidentTable';

/**
 * Service health (spec 6.8), in the order of the Microsoft 365 admin center: tabs, what the page is about, commands; then the issues
 * the organization has to act on, the ones being worked on, and the status of every service.
 */
export function HealthPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { id } = useParams();
  const health = useHealth();
  const prefs = useDigestPrefs();
  const [customizing, setCustomizing] = useState(false);
  const [days, setDays] = useState(30);
  const d = health.data;
  // M-279: the services this admin chose to see (empty = all); incidents follow the same choice.
  const chosen = prefs.data?.healthServices ?? [];
  const shows = (service: string) => chosen.length === 0 || chosen.includes(service);
  const incidentList = (items: Incident[], label: string) => (
    <IncidentTable
      me={me}
      rows={items}
      label={label}
      service={(code) => serviceName(t, { service: code, name: d?.services.find((s) => s.service === code)?.name })}
      onOpen={(i) => navigate(`/health/incidents/${i.id}`)}
    />
  );
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.health.service')}
      </Typography.Title>
      {health.isPending && <Spin />}
      {/* Read again every minute: one failure keeps the page, the open tab and what is being typed. */}
      <Loaded query={health} />
      {d && (
        <HealthTabs
          commands={
            <>
              <Typography.Paragraph>{t('health.about')}</Typography.Paragraph>
              <div className="ba-command-row">
                <Space wrap className="ba-toolbar ba-commands">
                  {can(me, 'SupportWrite') && <ReportIssueButton me={me} />}
                  {prefs.data && (
                    <Button icon={<SettingOutlined />} onClick={() => setCustomizing(true)}>
                      {t('health.customize.button')}
                    </Button>
                  )}
                  <IncidentEmailSwitch />
                </Space>
              </div>
            </>
          }
          items={[
            {
              key: 'overview',
              label: t('health.overview'),
              children: (
                <Space orientation="vertical" className="ba-full" size="large">
                  {d.open.some((i) => i.origin === 'Organization' && shows(i.service)) && (
                    <>
                      <Typography.Title level={2} className="ba-h3">
                        {t('health.toActOn')}
                      </Typography.Title>
                      {incidentList(d.open.filter((i) => i.origin === 'Organization' && shows(i.service)), t('health.toActOn'))}
                    </>
                  )}
                  <Typography.Title level={2} className="ba-h3">
                    {t('health.open')}
                  </Typography.Title>
                  {chosen.length > 0 && (
                    <Typography.Text type="secondary">{t('health.customize.showing', { count: chosen.length, total: d.services.length })}</Typography.Text>
                  )}
                  {incidentList(d.open.filter((i) => i.origin !== 'Organization' && shows(i.service)), t('health.open'))}
                  <Typography.Title level={2} className="ba-h3">
                    {t('health.services')}
                  </Typography.Title>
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
                </Space>
              ),
            },
            {
              key: 'history',
              label: t('health.issueHistory'),
              children: (
                <Space orientation="vertical" className="ba-full" size="middle">
                  <Segmented aria-label={t('health.historyRange')} value={days} onChange={(v) => setDays(v)} options={[7, 30].map((n) => ({ value: n, label: t('health.lastDays', { count: n }) }))} />
                  {incidentList(
                    d.history.filter((i) => shows(i.service) && Date.parse(d.generatedAt) - Date.parse(i.endAt ?? i.startAt) <= days * 86_400_000),
                    t('health.issueHistory'),
                  )}
                </Space>
              ),
            },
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
  const health = useHealth();
  const i = incident.data;
  return (
    <Drawer open size={640} onClose={onClose} title={i?.title ?? t(incident.isError ? 'error.title' : 'app.loading')}>
      {incident.isPending && <Spin />}
      {incident.isError && <ErrorView error={incident.error} onRetry={() => void incident.refetch()} />}
      {i && (
        <Space orientation="vertical" className="ba-full">
          <div className="ba-command-row">
            <Space className="ba-commands">
              <WatchIncidentButton id={i.id} />
            </Space>
          </div>
          <IncidentDetails me={me} incident={i} service={serviceName(t, { service: i.service, name: health.data?.services.find((s) => s.service === i.service)?.name })} />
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
  const kindsAll = ['Incident', 'Advisory'];
  const [kinds, setKinds] = useState<string[]>(p && p.healthKinds.length > 0 ? p.healthKinds : kindsAll);
  const ok = () => {
    if (!p) return;
    const all = value.length === services.length;
    save
      .mutateAsync({ frequency: p.frequency, services: p.services, extraEmails: p.extraEmails, incidentEmails: p.incidentEmails, healthServices: all ? [] : value, healthKinds: kinds.length === kindsAll.length ? [] : kinds })
      .then(() => {
        void message.success(t('common.saved'));
        onClose();
      })
      .catch((e: unknown) => void message.error(errorText(t, e)));
  };
  return (
    <Modal open title={t('health.customize.title')} onCancel={onClose} onOk={ok} okText={t('common.save')} okButtonProps={{ disabled: value.length === 0 || kinds.length === 0 }} confirmLoading={save.isPending}>
      <Typography.Paragraph type="secondary">{t('health.customize.help')}</Typography.Paragraph>
      <Checkbox.Group
        className="ba-vertical"
        value={value}
        onChange={(v) => setValue(v as string[])}
        options={services.map((s) => ({ value: s.service, label: serviceName(t, s) }))}
      />
      <Typography.Paragraph type="secondary" className="ba-gap">
        {t('health.customize.kinds')}
      </Typography.Paragraph>
      <Checkbox.Group className="ba-vertical" value={kinds} onChange={(v) => setKinds(v as string[])} options={kindsAll.map((k) => ({ value: k, label: t(`health.customize.kind.${k}`) }))} />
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
function HealthTabs({ commands, items }: { commands: ReactNode; items: { key: string; label: string; children: ReactNode }[] }) {
  const [active, setActive] = useState(items[0]?.key ?? '');
  const current = items.find((i) => i.key === active) ?? items[0];
  return (
    <Space orientation="vertical" className="ba-full ba-gap" size="middle">
      <Segmented className="ba-pivot" value={current?.key} onChange={(v) => setActive(String(v))} options={items.map((i) => ({ value: i.key, label: i.label }))} />
      <div>{commands}</div>
      {current?.children}
    </Space>
  );
}
