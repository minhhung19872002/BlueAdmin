import { useState } from 'react';
import { Alert, App, Button, Card, Col, DatePicker, Drawer, Form, Input, List, Modal, Row, Segmented, Select, Space, Spin, Statistic, Switch, Table, Tag, Typography } from 'antd';
import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import type { Dayjs } from 'dayjs';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import type { Me } from '../../api/me';
import {
  useOperatorIncidentActions,
  useOperatorIncident,
  useOperatorIncidents,
  useOperatorPostActions,
  useOperatorPosts,
  useOverview,
  useRenameTenant,
  useSupportList,
  type Incident,
  type OperatorPost,
  type PlatformTenant,
} from '../../api/service';
import { ErrorView } from '../../components/Pages';
import { TenantList, TenantPicker } from './Tenants';
import { errorText } from '../../components/Gated';
import { ListCut } from '../../components/ListCut';
import { Loaded } from '../../components/Loaded';
import { SourceState } from '../../components/SourceState';
import { formatDate } from '../../lib/format';
import { pickedDayEnd, pickedDayStart, pickedMoment, toPicker } from '../../lib/pickedDay';
import { useDiscardGuard } from '../../lib/useDiscardGuard';
import { serviceName, statusColor } from '../health/healthFormat';
import { IncidentDetails, IncidentTable } from '../health/IncidentTable';
import { SupportTable } from '../support/SupportTable';
import { SupportThread } from '../support/SupportThread';

const services = ['ID', 'MAIL', 'CHAT', 'DRIVE', 'OFFICE', 'SITE', 'ADMIN'];
const incidentStatuses = ['Investigating', 'ServiceDegraded', 'ServiceInterrupted', 'Restoring', 'ExtendedRecovery', 'InvestigationSuspended', 'Resolved', 'FalsePositive', 'PostIncidentReport'];
const categories = ['PlanForChange', 'StayInformed', 'PreventOrFix'];
const tags = ['MAJOR_UPDATE', 'ADMIN_IMPACT', 'USER_IMPACT', 'DATA_PRIVACY', 'NEW_FEATURE', 'FEATURE_UPDATE', 'DEFERRED_FEATURE', 'RETIREMENT'];

/** Platform overview for operators (spec 7). */
export function OperatorOverviewPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const o = useOverview();
  const [renaming, setRenaming] = useState<PlatformTenant | null>(null);
  const d = o.data;
  // Read again every minute: one refresh that fails must not take the page, or a dialog open on it, away.
  if (o.isError && !d) return <ErrorView error={o.error} onRetry={() => void o.refetch()} />;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.operator.overview')}
      </Typography.Title>
      <Loaded query={o} />
      <Row gutter={[16, 16]}>
        {[
          ['openIncidents', '/operator/incidents'],
          ['openSupport', '/operator/support'],
          ['overdueSupport', '/operator/support?overdue=true'],
          ['openPurchaseRequests', '/operator/support?kind=Commercial'],
        ].map(([k, to]) => (
          <Col key={k} xs={24} sm={12} lg={6}>
            <Card
              hoverable
              role="link"
              tabIndex={0}
              onClick={() => navigate(to)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') navigate(to);
              }}
              loading={o.isPending}
            >
              <Statistic title={t(`operator.stat.${k}`)} value={d ? (d[k as keyof typeof d] as number) : 0} />
            </Card>
          </Col>
        ))}
      </Row>
      <Typography.Title level={2} className="ba-h3">
        {t('operator.services')}
      </Typography.Title>
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('operator.services')}>
        <Table
          rowKey="service"
          size="small"
          loading={o.isPending}
          dataSource={d?.services ?? []}
          pagination={false}
          columns={[
            { title: t('health.col.service'), key: 'name', render: (_, s) => serviceName(t, s) },
            { title: t('health.col.status'), dataIndex: 'status', render: (v: string) => <Tag color={statusColor[v] ?? 'default'}>{t(`health.status.${v}`)}</Tag> },
          ]}
        />
      </div>
      <Typography.Title level={2} className="ba-h3">
        {t('operator.tenants')}
      </Typography.Title>
      {d && !d.tenants.ok && d.tenants.state !== 'AwaitingBlueId' && <SourceState result={d.tenants} systemName={t('systems.ID')} onRetry={() => void o.refetch()} />}
      {d && !d.tenants.ok && d.tenants.state === 'AwaitingBlueId' && (
        <Typography.Paragraph type="secondary">
          {t('operator.tenantsAwaiting', { request: d.tenants.request ?? '' })}{' '}
          {d.platformAdminUrl && (
            <Typography.Link href={d.platformAdminUrl} target="_blank" rel="noopener noreferrer">
              {t('operator.platformAdmin')}
            </Typography.Link>
          )}
        </Typography.Paragraph>
      )}
      {d?.tenants.ok && (
        <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
          <Table<PlatformTenant>
            rowKey="id"
            size="small"
            dataSource={d.tenants.value ?? []}
            locale={{ emptyText: t('operator.noTenants') }}
            pagination={{ pageSize: 50, hideOnSinglePage: true }}
            columns={[
              { title: t('operator.tenantCol.name'), dataIndex: 'name' },
              { title: t('operator.tenantCol.slug'), dataIndex: 'slug' },
              { title: t('operator.tenantCol.status'), dataIndex: 'status', render: (v?: string) => (v ? <Tag>{t(`operator.tenantStatus.${v}`, { defaultValue: v })}</Tag> : '') },
              { title: t('operator.tenantCol.domains'), dataIndex: 'domains', render: (v?: string[]) => (v ?? []).join(', ') },
              { title: t('operator.tenantCol.users'), dataIndex: 'users', align: 'right' },
              { title: t('operator.tenantCol.region'), dataIndex: 'dataRegion' },
              {
                title: t('operator.tenantCol.actions'),
                key: 'actions',
                render: (_, v) => (
                  <Button type="link" size="small" aria-label={`${t('operator.rename.button')}: ${v.name}`} onClick={() => setRenaming(v)}>
                    {t('operator.rename.button')}
                  </Button>
                ),
              },
            ]}
          />
        </div>
      )}
      {renaming && <RenameTenant tenant={renaming} onClose={() => setRenaming(null)} />}
    </div>
  );
}

/** Another short name: the organization's own addresses change with it, so the operator reads what moves first. */
function RenameTenant({ tenant, onClose }: { tenant: PlatformTenant; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const rename = useRenameTenant();
  const [form] = Form.useForm<{ slug: string }>();
  const save = (v: { slug: string }) =>
    rename
      .mutateAsync({ id: tenant.id, slug: v.slug.trim() })
      .then(() => {
        void message.success(t('common.saved'));
        onClose();
      })
      .catch((e: unknown) => void message.error(errorText(t, e)));
  return (
    <Modal open title={t('operator.rename.title', { name: tenant.name })} onCancel={onClose} onOk={form.submit} okText={t('common.save')} confirmLoading={rename.isPending}>
      <Alert className="ba-gap" type="warning" showIcon title={t('operator.rename.warning')} />
      <Form form={form} layout="vertical" initialValues={{ slug: tenant.slug }} onFinish={(v) => void save(v)}>
        <Form.Item
          name="slug"
          label={t('operator.tenantCol.slug')}
          extra={t('operator.rename.help')}
          rules={[{ required: true, pattern: /^(?!.*--)[a-z0-9][a-z0-9-]{1,48}[a-z0-9]$/, message: t('error.slug_not_an_address') }]}
        >
          <Input autoComplete="off" maxLength={50} />
        </Form.Item>
      </Form>
    </Modal>
  );
}

/** Support desk (spec 7). */
export function OperatorSupportPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { id } = useParams();
  const initial = new URLSearchParams(window.location.search);
  const [f, setF] = useState<Record<string, string>>({
    status: 'open',
    ...(initial.get('overdue') ? { overdue: 'true' } : {}),
    ...(initial.get('kind') ? { kind: initial.get('kind')! } : {}),
  });
  const list = useSupportList(true, f);
  const set = (k: string, v?: string) => {
    const next = { ...f };
    if (v) next[k] = v;
    else delete next[k];
    setF(next);
  };
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.operator.support')}
      </Typography.Title>
      <Segmented className="ba-gap ba-pivot" aria-label={t('support.filterLabel')} value={f.status} onChange={(v) => set('status', v)}
        options={['open', 'closed', 'all'].map((k) => ({ value: k, label: t(`support.filter.${k}`) }))} />
      <Space wrap className="ba-toolbar">
        <Input.Search allowClear className="ba-search-inline" placeholder={t('operator.searchDesk')} aria-label={t('operator.searchDesk')} onSearch={(v) => set('q', v.trim())} />
        <Select allowClear aria-label={t('support.severity')} placeholder={t('support.severity')} className="ba-domain-select" value={f.severity} onChange={(v?: string) => set('severity', v)}
          options={['A', 'B', 'C'].map((s) => ({ value: s, label: t(`support.severities.${s}`) }))} />
        <Select allowClear aria-label={t('support.assignedTo')} placeholder={t('support.assignedTo')} className="ba-domain-select" value={f.assigned} onChange={(v?: string) => set('assigned', v)}
          options={['me', 'none'].map((s) => ({ value: s, label: t(`operator.assigned.${s}`) }))} />
        <Select allowClear aria-label={t('operator.kind')} placeholder={t('operator.kind')} className="ba-domain-select" value={f.kind} onChange={(v?: string) => set('kind', v)}
          options={['Technical', 'ServiceIssue', 'Commercial'].map((s) => ({ value: s, label: t(`support.kind.${s}`) }))} />
        <Space>
          <Switch checked={f.overdue === 'true'} onChange={(v) => set('overdue', v ? 'true' : undefined)} aria-label={t('support.overdue')} />
          <Typography.Text>{t('support.overdue')}</Typography.Text>
        </Space>
        <Space>
          <Switch checked={f.nudged === 'true'} onChange={(v) => set('nudged', v ? 'true' : undefined)} aria-label={t('nudge.waiting')} />
          <Typography.Text>{t('nudge.waiting')}</Typography.Text>
        </Space>
        <Space>
          <Switch checked={f.escalated === 'true'} onChange={(v) => set('escalated', v ? 'true' : undefined)} aria-label={t('escalation.filter')} />
          <Typography.Text>{t('escalation.filter')}</Typography.Text>
        </Space>
      </Space>
      <Loaded query={list}>
        <ListCut show={list.data?.more} text={t('operator.cutRequests', { count: list.data?.items.length })} />
        <SupportTable me={me} operator rows={list.data?.items ?? []} loading={list.isFetching} onOpen={(r) => navigate(`/operator/support/${r.id}`)} />
      </Loaded>
      {id && <SupportThread me={me} id={id} operator onClose={() => navigate('/operator/support')} />}
    </div>
  );
}

interface IncidentForm {
  service: string;
  classification: string;
  origin: string;
  status: string;
  titleEn: string;
  titleVi?: string;
  impactEn: string;
  impactVi?: string;
  affectedTenants?: string[];
  publishAt?: Dayjs;
}

/** Incidents and advisories authored by operators (spec 7). */
export function OperatorIncidentsPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const list = useOperatorIncidents();
  const actions = useOperatorIncidentActions();
  const [creating, setCreating] = useState(false);
  const [updating, setUpdating] = useState<Incident | null>(null);
  const [view, setView] = useState('open');
  const [openId, setOpenId] = useState<string | null>(null);
  const [form] = Form.useForm<IncidentForm>();
  const [upd] = Form.useForm<{ status: string; en: string; vi?: string }>();
  const createGuard = useDiscardGuard(() => {
    setCreating(false);
    form.resetFields();
  });
  const updateGuard = useDiscardGuard(() => setUpdating(null));
  const fail = (e: unknown) => void message.error(errorText(t, e));
  // Every organization, or the chosen ones, sees it and it cannot be deleted afterwards: ask first.
  const publish = (v: IncidentForm) =>
    void modal.confirm({
      title: t('operator.publishTitle', { title: v.titleEn }),
      content: t(v.affectedTenants?.length ? 'operator.publishBodyChosen' : 'operator.publishBodyAll'),
      okText: t('operator.publish'),
      cancelText: t('home.cancel'),
      onOk: () =>
        actions.create
          .mutateAsync({
            service: v.service,
            classification: v.classification,
            origin: v.origin,
            status: v.status,
            title: text(v.titleEn, v.titleVi),
            impact: text(v.impactEn, v.impactVi),
            affectedTenants: v.affectedTenants?.length ? v.affectedTenants : null,
            publishAt: pickedMoment(v.publishAt, me.timeZone),
          })
          .then(createGuard.done, fail),
    });
  const text = (en: string, vi?: string): Record<string, string> => (vi ? { en, vi } : { en });
  const rows = (view === 'open' ? list.data?.open : list.data?.history) ?? [];
  const opened = useOperatorIncident(openId);
  const shown = opened.data;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.operator.incidents')}
      </Typography.Title>
      <Segmented className="ba-gap ba-pivot" aria-label={t('health.col.status')} value={view} onChange={(v) => setView(v)}
        options={['open', 'history'].map((k) => ({ value: k, label: t(`health.${k}`) }))} />
      <div className="ba-command-row">
        <Space className="ba-toolbar ba-commands">
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreating(true)}>
            {t('operator.newIncident')}
          </Button>
        </Space>
      </div>
      <Loaded query={list}>
      <IncidentTable me={me} rows={rows} loading={list.isFetching} label={t(`health.${view}`)} service={(v) => t(`systems.${v}`)} showTenants onOpen={(i) => setOpenId(i.id)} />
      </Loaded>
      <Drawer open={!!openId} size={640} title={shown?.title ?? t(opened.isError ? 'error.title' : 'app.loading')} onClose={() => setOpenId(null)} destroyOnHidden>
        {openId && opened.isPending && <Spin />}
        {opened.isError && !shown && <ErrorView error={opened.error} onRetry={() => void opened.refetch()} />}
        {shown && (
          <>
            {shown.isOpen && (
              <div className="ba-command-row">
                <Space className="ba-commands">
                  <Button
                    onClick={() => {
                      upd.setFieldsValue({ status: shown.status, en: '', vi: '' });
                      setUpdating(shown);
                    }}
                  >
                    {t('operator.addUpdate')}
                  </Button>
                </Space>
              </div>
            )}
            <IncidentDetails me={me} incident={shown} service={t(`systems.${shown.service}`)} showTenants />
          </>
        )}
      </Drawer>
      <Drawer open={creating} size={640} title={t('operator.newIncident')} onClose={createGuard.close} destroyOnHidden>
        <Form<IncidentForm>
          form={form}
          layout="vertical"
          initialValues={{ service: 'MAIL', classification: 'Incident', origin: 'Platform', status: 'Investigating' }}
          onValuesChange={createGuard.changed}
          onFinish={publish}
        >
          <Form.Item name="service" label={t('health.col.service')}>
            <Select options={services.map((s) => ({ value: s, label: t(`systems.${s}`) }))} />
          </Form.Item>
          <Form.Item name="classification" label={t('operator.classification')}>
            <Select options={['Incident', 'Advisory'].map((s) => ({ value: s, label: t(`health.classification.${s}`) }))} />
          </Form.Item>
          <Form.Item name="origin" label={t('health.origin.label')}>
            <Select options={['Platform', 'Organization'].map((s) => ({ value: s, label: t(`health.origin.${s}`) }))} />
          </Form.Item>
          <Form.Item name="status" label={t('health.col.status')}>
            <Select options={incidentStatuses.map((s) => ({ value: s, label: t(`health.incidentStatus.${s}`) }))} />
          </Form.Item>
          <Form.Item name="titleEn" label={t('operator.titleEn')} rules={[{ required: true, whitespace: true, message: t('users.required') }]}>
            <Input maxLength={300} />
          </Form.Item>
          <Form.Item name="titleVi" label={t('operator.titleVi')}>
            <Input maxLength={300} />
          </Form.Item>
          <Form.Item name="impactEn" label={t('operator.impactEn')} rules={[{ required: true, whitespace: true, message: t('users.required') }]}>
            <Input.TextArea rows={4} maxLength={4000} />
          </Form.Item>
          <Form.Item name="impactVi" label={t('operator.impactVi')}>
            <Input.TextArea rows={4} maxLength={4000} />
          </Form.Item>
          <Form.Item name="affectedTenants" label={t('operator.col.tenants')} extra={t('operator.tenantsHelp')}>
            <TenantPicker />
          </Form.Item>
          <Form.Item name="publishAt" label={t('operator.publishAt')}>
            <DatePicker showNow={false} showTime={{ format: 'HH:mm' }} format="YYYY-MM-DD HH:mm" />
          </Form.Item>
          <Button type="primary" htmlType="submit" loading={actions.create.isPending}>
            {t('operator.publish')}
          </Button>
        </Form>
      </Drawer>
      <Modal
        open={!!updating}
        title={updating?.title}
        okText={t('operator.publish')}
        cancelText={t('home.cancel')}
        confirmLoading={actions.update.isPending}
        onCancel={updateGuard.close}
        mask={{ closable: false }}
        onOk={() =>
          upd.validateFields().then(
            (v) => actions.update.mutateAsync({ id: updating!.id, status: v.status, text: text(v.en, v.vi) }).then(updateGuard.done, fail),
            () => undefined,
          )
        }
      >
        <Form form={upd} layout="vertical" onValuesChange={updateGuard.changed}>
          <Form.Item name="status" label={t('health.col.status')}>
            <Select options={incidentStatuses.map((s) => ({ value: s, label: t(`health.incidentStatus.${s}`) }))} />
          </Form.Item>
          <Form.Item name="en" label={t('operator.updateEn')} rules={[{ required: true, whitespace: true, message: t('users.required') }]}>
            <Input.TextArea rows={3} maxLength={4000} />
          </Form.Item>
          <Form.Item name="vi" label={t('operator.updateVi')}>
            <Input.TextArea rows={3} maxLength={4000} />
          </Form.Item>
        </Form>
      </Modal>
    </div>
  );
}

interface PostForm {
  titleEn: string;
  titleVi?: string;
  bodyEn: string;
  bodyVi?: string;
  category: string;
  services?: string[];
  tags?: string[];
  audience?: string[];
  actBy?: Dayjs;
  rolloutStartAt?: Dayjs;
  rolloutEndAt?: Dayjs;
  publishedAt?: Dayjs;
}

/** Message center posts authored by operators (spec 7). */
export function OperatorPostsPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const list = useOperatorPosts();
  const actions = useOperatorPostActions();
  const [editing, setEditing] = useState<OperatorPost | 'new' | null>(null);
  const [form] = Form.useForm<PostForm>();
  const guard = useDiscardGuard(() => setEditing(null));
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const open = (p: OperatorPost | 'new') => {
    form.setFieldsValue(
      p === 'new'
        ? { titleEn: '', titleVi: '', bodyEn: '', bodyVi: '', category: 'StayInformed', services: [], tags: [], audience: [], actBy: undefined, rolloutStartAt: undefined, rolloutEndAt: undefined, publishedAt: undefined }
        : {
            titleEn: p.title.en ?? '',
            titleVi: p.title.vi,
            bodyEn: p.body.en ?? '',
            bodyVi: p.body.vi,
            category: p.category,
            services: p.services,
            tags: p.tags,
            audience: p.audience ?? [],
            actBy: toPicker(p.actBy, me.timeZone),
            rolloutStartAt: toPicker(p.rolloutStartAt, me.timeZone),
            rolloutEndAt: toPicker(p.rolloutEndAt, me.timeZone),
            publishedAt: toPicker(p.publishedAt, me.timeZone),
          },
    );
    setEditing(p);
  };
  const was = editing === 'new' ? null : editing;
  const pair = (en: string, vi?: string): Record<string, string> => (vi ? { en, vi } : { en });
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.operator.posts')}
      </Typography.Title>
      <div className="ba-command-row">
        <Space className="ba-toolbar ba-commands">
          <Button type="primary" icon={<PlusOutlined />} onClick={() => open('new')}>
            {t('operator.newPost')}
          </Button>
        </Space>
      </div>
      <Loaded query={list}>
      <ListCut show={list.data?.more} text={t('operator.cutPosts', { count: list.data?.items.length })} />
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
      <Table<OperatorPost>
        rowKey="id"
        loading={list.isFetching}
        dataSource={list.data?.items ?? []}
        columns={[
          {
            title: t('operator.col.title'),
            key: 'title',
            render: (_, r) => (
              <Button type="link" className="ba-link-cell" onClick={() => open(r)}>
                {r.title[me.locale.startsWith('vi') ? 'vi' : 'en'] ?? r.title.en}
              </Button>
            ),
          },
          { title: t('messages.col.category'), dataIndex: 'category', render: (v: string) => t(`messages.categories.${v}`) },
          { title: t('operator.col.tenants'), dataIndex: 'audience', render: (v: string[] | null) => <TenantList ids={v} /> },
          { title: t('operator.col.helpful'), key: 'helpful', render: (_, r) => t('operator.helpfulCounts', { yes: r.helpful, no: r.notHelpful, off: r.notRelevant }) },
          {
            title: t('messages.col.published'),
            dataIndex: 'publishedAt',
            render: (v: string, r) => (
              <Space>
                {formatDate(v, me.locale, me.timeZone)}
                {r.scheduled && <Tag>{t('operator.scheduled')}</Tag>}
              </Space>
            ),
          },
        ]}
      />
      </div>
      </Loaded>
      <Drawer open={editing !== null} size={720} mask={{ closable: false }} title={editing === 'new' ? t('operator.newPost') : t('operator.editPost')} onClose={guard.close}>
        {editing !== null && editing !== 'new' && !!editing.comments?.length && (
          <List
            bordered
            size="small"
            className="ba-gap"
            header={t('operator.postComments')}
            dataSource={editing.comments}
            pagination={editing.comments.length > 5 && { pageSize: 5, size: 'small' }}
            renderItem={(c) => <List.Item>{c}</List.Item>}
          />
        )}
        {editing !== null && editing !== 'new' && (
          <div className="ba-command-row">
            <Space className="ba-commands">
              <Button
                icon={<DeleteOutlined />}
                onClick={() =>
                  modal.confirm({
                    title: t('operator.deletePost'),
                    okText: t('operator.delete'),
                    cancelText: t('home.cancel'),
                    okButtonProps: { danger: true },
                    onOk: () => actions.remove.mutateAsync(editing.id).then(guard.done, fail),
                  })
                }
              >
                {t('operator.delete')}
              </Button>
            </Space>
          </div>
        )}
        <Form<PostForm>
          form={form}
          layout="vertical"
          onValuesChange={guard.changed}
          onFinish={(v) =>
            void actions.save
              .mutateAsync({
                id: was?.id,
                updatedAt: was?.updatedAt,
                body: {
                  title: pair(v.titleEn, v.titleVi),
                  body: pair(v.bodyEn, v.bodyVi),
                  category: v.category,
                  services: v.services ?? [],
                  tags: v.tags ?? [],
                  audience: v.audience?.length ? v.audience : null,
                  actBy: pickedDayEnd(v.actBy, me.timeZone, was?.actBy),
                  rolloutStartAt: pickedDayStart(v.rolloutStartAt, me.timeZone, was?.rolloutStartAt),
                  rolloutEndAt: pickedDayEnd(v.rolloutEndAt, me.timeZone, was?.rolloutEndAt),
                  publishedAt: pickedMoment(v.publishedAt, me.timeZone, was?.publishedAt),
                },
              })
              .then(guard.done, fail)
          }
        >
          <Form.Item name="titleEn" label={t('operator.titleEn')} rules={[{ required: true, whitespace: true, message: t('users.required') }]}>
            <Input maxLength={300} />
          </Form.Item>
          <Form.Item name="titleVi" label={t('operator.titleVi')}>
            <Input maxLength={300} />
          </Form.Item>
          <Form.Item name="bodyEn" label={t('operator.bodyEn')} rules={[{ required: true, whitespace: true, message: t('users.required') }]}>
            <Input.TextArea rows={8} maxLength={20000} />
          </Form.Item>
          <Form.Item name="bodyVi" label={t('operator.bodyVi')}>
            <Input.TextArea rows={8} maxLength={20000} />
          </Form.Item>
          <Form.Item name="category" label={t('messages.col.category')}>
            <Select options={categories.map((c) => ({ value: c, label: t(`messages.categories.${c}`) }))} />
          </Form.Item>
          <Form.Item name="services" label={t('messages.col.services')}>
            <Select mode="multiple" options={services.map((s) => ({ value: s, label: t(`systems.${s}`) }))} />
          </Form.Item>
          <Form.Item name="tags" label={t('messages.tag')}>
            <Select mode="multiple" options={tags.map((c) => ({ value: c, label: t(`messages.tags.${c}`) }))} />
          </Form.Item>
          <Form.Item name="audience" label={t('operator.col.tenants')} extra={t('operator.tenantsHelp')}>
            <TenantPicker />
          </Form.Item>
          <Form.Item name="actBy" label={t('messages.col.actBy')}>
            <DatePicker showNow={false} />
          </Form.Item>
          <Form.Item name="rolloutStartAt" label={t('operator.rolloutStart')} extra={t('operator.rolloutHelp')}>
            <DatePicker showNow={false} />
          </Form.Item>
          <Form.Item
            name="rolloutEndAt"
            label={t('operator.rolloutEnd')}
            dependencies={['rolloutStartAt']}
            rules={[
              ({ getFieldValue }) => ({
                validator: (_, end?: Dayjs | null) => {
                  const start = getFieldValue('rolloutStartAt') as Dayjs | null | undefined;
                  return !end || (start && !end.isBefore(start, 'day')) ? Promise.resolve() : Promise.reject(new Error(t('error.rollout_invalid')));
                },
              }),
            ]}
          >
            <DatePicker showNow={false} />
          </Form.Item>
          <Form.Item name="publishedAt" label={t('operator.publishAt')}>
            <DatePicker showNow={false} showTime={{ format: 'HH:mm' }} format="YYYY-MM-DD HH:mm" />
          </Form.Item>
          <Button type="primary" htmlType="submit" loading={actions.save.isPending}>
            {t('common.save')}
          </Button>
        </Form>
      </Drawer>
    </div>
  );
}
