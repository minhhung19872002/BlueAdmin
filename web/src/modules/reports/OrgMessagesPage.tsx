import { useState } from 'react';
import { Alert, App, Button, Card, Col, Drawer, Dropdown, Input, Modal, Row, Segmented, Select, Space, Spin, Statistic, Table, Tag, Typography } from 'antd';
import { PlusOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { fold } from '../../lib/settingsSearch';
import type { Me } from '../../api/me';
import {
  orgMessageObjectives, orgMessagesExportUrl, orgMessageStatuses, useOrgMessageActivity, useOrgMessages, useOrgMessagesActivity,
  type OrgMessage, type OrgMessageDay, type OrgMessageInput, type OrgMessages, type OrgMessageStatus, type OrgMessageStep,
} from '../../api/orgMessages';
import { ExportButton } from '../../components/ExportButton';
import { errorText } from '../../components/Gated';
import { LineChart } from '../../components/LineChart';
import { Facts } from '../../components/Facts';
import { Loaded } from '../../components/Loaded';
import { ErrorView } from '../../components/Pages';
import { formatDate, formatDateTime, formatNumber } from '../../lib/format';
import { OrgMessageEditor, templateMessage, templates } from './OrgMessageEditor';

const color: Partial<Record<OrgMessageStatus, string>> = { ACTIVE: 'success', PENDING: 'warning', REJECTED: 'error', SCHEDULED: 'processing' };
const text = (v: Partial<Record<string, string>>, locale: string) => v[locale] ?? v.en ?? Object.values(v)[0] ?? '';
/** Of the people who saw it, how many clicked. */
const rate = (m: { shown: number; clicked: number }, locale: string) => (m.shown === 0 ? '—' : `${formatNumber(Math.round((m.clicked * 1000) / m.shown) / 10, locale)}%`);

/** Reports › Organizational messages (docs/11 M-273, M-274): short messages for the organization's own people inside the Blue products. */
export function OrgMessagesPage({ me }: { me: Me }) {
  const { t, i18n } = useTranslation();
  const { message } = App.useApp();
  const { get, save, move } = useOrgMessages();
  const [view, setView] = useState<'messages' | 'activity'>('messages');
  const [status, setStatus] = useState<OrgMessageStatus | ''>('');
  const [objective, setObjective] = useState('');
  const [search, setSearch] = useState('');
  const [editing, setEditing] = useState<{ id?: string; updatedAt?: string; value?: OrgMessageInput } | null>(null);
  const [openId, setOpenId] = useState<string | null>(null);
  const d = get.data;
  const open = d?.messages.find((m) => m.id === openId);
  const when = (v: string) => formatDateTime(v, me.locale, me.timeZone);
  const count = (v: number) => formatNumber(v, me.locale);
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const silent = d?.products.filter((p) => !p.showsMessages) ?? [];

  const store = async (value: OrgMessageInput, submit: boolean) => {
    try {
      const saved = await save.mutateAsync({ id: editing?.id, updatedAt: editing?.updatedAt, value });
      // Kept from here on: sending it again must not make a second one.
      setEditing({ id: saved.id, value });
      if (submit) await move.mutateAsync({ id: saved.id, step: 'submit' });
      void message.success(t(submit ? (d?.canApprove ? 'orgMessages.approved' : 'orgMessages.submitted') : 'common.saved'));
      setEditing(null);
    } catch (e) {
      fail(e);
    }
  };

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.reports.messages')}
      </Typography.Title>
      <Typography.Paragraph type="secondary">{t('orgMessages.intro')}</Typography.Paragraph>
      <Segmented
        className="ba-gap ba-pivot"
        aria-label={t('orgMessages.view')}
        value={view}
        onChange={(v) => setView(v as 'messages' | 'activity')}
        options={[{ value: 'messages', label: t('orgMessages.manage') }, { value: 'activity', label: t('orgMessages.review') }]}
      />
      <div className="ba-command-row">
        <Space wrap className="ba-toolbar ba-commands">
          {d?.canWrite && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => setEditing({})}>
              {t('orgMessages.create')}
            </Button>
          )}
          {d?.canWrite && (
            <Dropdown
              trigger={['click']}
              menu={{ items: templates.map((k) => ({ key: k, label: t(`orgMessages.templates.${k}.title`) })), onClick: ({ key }) => setEditing({ value: templateMessage(i18n, key, me.timeZone) }) }}
            >
              <Button>{t('orgMessages.fromTemplate')}</Button>
            </Dropdown>
          )}
          <ExportButton href={orgMessagesExportUrl}>
            {t('orgMessages.export')}
          </ExportButton>
        </Space>
      </div>
      {silent.length > 0 && <Alert type="info" showIcon className="ba-gap" title={t('orgMessages.silent', { products: silent.map((p) => t(`systems.${p.product}`)).join(', ') })} />}
      {view === 'activity' && <Review me={me} />}
      {view === 'messages' && (<Loaded query={get}>
      <Space wrap className="ba-gap">
      <Input.Search allowClear className="ba-filter-wide" aria-label={t('orgMessages.search')} placeholder={t('orgMessages.search')} value={search} onChange={(e) => setSearch(e.target.value)} />
      <Select
        aria-label={t('orgMessages.objective')}
        className="ba-filter-wide"
        value={objective}
        onChange={setObjective}
        options={[{ value: '', label: t('orgMessages.anyObjective') }, ...orgMessageObjectives.map((o) => ({ value: o, label: t(`orgMessages.objectives.${o}`) }))]}
      />
      <Select
        aria-label={t('orgMessages.status')}
        className="ba-filter-select"
        value={status}
        onChange={setStatus}
        options={[{ value: '' as const, label: t('orgMessages.anyStatus') }, ...orgMessageStatuses.map((s) => ({ value: s, label: t(`orgMessages.state.${s}`) }))]}
      />
      </Space>
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('nav.reports.messages')}>
        <Table<OrgMessage>
          rowKey="id"
          loading={get.isPending}
          dataSource={(d?.messages ?? []).filter((m) => (!status || m.status === status) && (!objective || m.objective === objective) && Object.values(m.title).some((x) => fold(x).includes(fold(search.trim()))))}
          pagination={{ pageSize: 25, hideOnSinglePage: true, showSizeChanger: false }}
          locale={{ emptyText: t('orgMessages.none') }}
          columns={[
            {
              title: t('orgMessages.title'),
              key: 'title',
              render: (_, m) => (
                <Button type="link" className="ba-link-cell" onClick={() => setOpenId(m.id)}>
                  {text(m.title, i18n.language)}
                </Button>
              ),
            },
            { title: t('orgMessages.status'), dataIndex: 'status', render: (s: OrgMessageStatus) => <Tag color={color[s]}>{t(`orgMessages.state.${s}`)}</Tag> },
            { title: t('orgMessages.products'), dataIndex: 'products', render: (v: string[]) => v.map((p) => t(`systems.${p}`)).join(', ') },
            { title: t('orgMessages.start'), dataIndex: 'startAt', render: when },
            { title: t('orgMessages.end'), dataIndex: 'endAt', render: when },
            { title: t('orgMessages.shown'), dataIndex: 'shown', render: count },
            { title: t('orgMessages.clicked'), dataIndex: 'clicked', render: count },
            { title: t('orgMessages.dismissed'), dataIndex: 'dismissed', render: count },
            { title: t('orgMessages.rate'), key: 'rate', render: (_, m) => rate(m, me.locale) },
          ]}
        />
      </div>
      </Loaded>)}
      {open && d && (
        <Details
          me={me}
          busy={move.isPending}
          data={d}
          m={open}
          onClose={() => setOpenId(null)}
          onEdit={(copy) => {
            setOpenId(null);
            setEditing({ id: copy ? undefined : open.id, updatedAt: open.updatedAt, value: open });
          }}
          onMove={(step, note) =>
            move.mutateAsync({ id: open.id, step, note }).then(() => {
              void message.success(t('common.saved'));
              if (step === 'delete') setOpenId(null);
              return true;
            }, (e: unknown) => {
              fail(e);
              return false;
            })
          }
        />
      )}
      {editing && d && (
        <OrgMessageEditor
          timeZone={me.timeZone}
          value={editing.value}
          products={d.products}
          canApprove={d.canApprove}
          busy={save.isPending || move.isPending}
          onClose={() => setEditing(null)}
          onSave={(v, submit) => void store(v, submit)}
        />
      )}
    </div>
  );
}

/** How messages do together (docs/11 M-274): seen, clicked and closed per day. */
function Review({ me }: { me: Me }) {
  const { t } = useTranslation();
  const [days, setDays] = useState(30);
  const q = useOrgMessagesActivity(days);
  const list = q.data ?? [];
  const total = { shown: 0, clicked: 0, dismissed: 0 };
  for (const d of list) for (const k of ['shown', 'clicked', 'dismissed'] as const) total[k] += d[k];
  const day = (v: string) => formatDate(`${v}T00:00:00Z`, me.locale, 'UTC');
  return (
    <Space orientation="vertical" className="ba-full">
      <Segmented aria-label={t('reports.period')} value={days} onChange={(v) => setDays(Number(v))} options={[7, 30, 90, 180].map((v) => ({ value: v, label: t(`reports.periods.D${v}`) }))} />
      {q.isError && <ErrorView error={q.error} onRetry={() => void q.refetch()} />}
      {q.isPending && <Spin />}
      {q.data && (
        <>
          <Row gutter={[16, 16]}>
            {(['shown', 'clicked', 'dismissed'] as const).map((k) => (
              <Col key={k} xs={12} md={6}>
                <Card size="small">
                  <Statistic title={t(`orgMessages.total.${k}`)} value={formatNumber(total[k], me.locale)} />
                </Card>
              </Col>
            ))}
            <Col xs={12} md={6}>
              <Card size="small">
                <Statistic title={t('orgMessages.rate')} value={rate(total, me.locale)} />
              </Card>
            </Col>
          </Row>
          <Card>
            <LineChart
              title={t('orgMessages.review')}
              x={list.map((d) => d.date)}
              series={(['shown', 'clicked', 'dismissed'] as const).map((k) => ({ key: k, label: t(`orgMessages.total.${k}`), values: list.map((d) => d[k]) }))}
              locale={me.locale}
              formatX={day}
            />
          </Card>
          <Typography.Text type="secondary">{t('orgMessages.reviewHelp')}</Typography.Text>
        </>
      )}
    </Space>
  );
}

function Details({ me, busy, data, m, onClose, onEdit, onMove }: {
  me: Me;
  busy: boolean;
  data: OrgMessages;
  m: OrgMessage;
  onClose: () => void;
  onEdit: (copy: boolean) => void;
  /** False when it did not work: the reason is on screen already. */
  onMove: (step: OrgMessageStep, note?: string) => Promise<boolean>;
}) {
  const { t, i18n } = useTranslation();
  const { modal } = App.useApp();
  const days = useOrgMessageActivity(m.id);
  const [deciding, setDeciding] = useState<'approve' | 'reject' | null>(null);
  const [note, setNote] = useState('');
  const count = (v: number) => formatNumber(v, me.locale);
  const name = text(m.title, i18n.language);
  const live = m.status === 'SCHEDULED' || m.status === 'ACTIVE';
  const confirm = (step: 'cancel' | 'delete') =>
    modal.confirm({ title: t(`orgMessages.${step}Title`, { name }), content: t(`orgMessages.${step}Body`), okText: t(`orgMessages.${step}`), cancelText: t('home.cancel'), onOk: () => onMove(step) });
  const rows: [string, string][] = [
    [t('orgMessages.products'), m.products.map((p) => t(`systems.${p}`)).join(', ')],
    [t('orgMessages.recipients'), m.groups.length ? m.groups.map((g) => g.name).join(', ') : t('orgMessages.everyone')],
    [t('orgMessages.start'), formatDateTime(m.startAt, me.locale, me.timeZone)],
    [t('orgMessages.end'), formatDateTime(m.endAt, me.locale, me.timeZone)],
    [t('orgMessages.objective'), t(`orgMessages.objectives.${m.objective}`)],
    [t('orgMessages.repeat'), t(`orgMessages.repeats.${m.repeatDays}`)],
    [t('orgMessages.author'), m.authorName ?? ''],
    ...(m.decidedAt ? [[t('orgMessages.decided'), `${m.decidedByName ?? ''} · ${formatDateTime(m.decidedAt, me.locale, me.timeZone)}`] as [string, string]] : []),
    ...(m.decisionNote ? [[t('orgMessages.note'), m.decisionNote] as [string, string]] : []),
  ];
  return (
    <Drawer open size="large" title={name} onClose={onClose}>
      <Space wrap className="ba-toolbar ba-commands ba-gap">
        {m.status === 'PENDING' && data.canApprove && (
          <>
            <Button type="primary" onClick={() => setDeciding('approve')}>
              {t('orgMessages.approve')}
            </Button>
            <Button onClick={() => setDeciding('reject')}>{t('orgMessages.reject')}</Button>
          </>
        )}
        {data.canWrite && (m.status === 'DRAFT' || m.status === 'REJECTED') && <Button onClick={() => onEdit(false)}>{t('common.edit')}</Button>}
        {data.canWrite && <Button onClick={() => onEdit(true)}>{t('orgMessages.copy')}</Button>}
        {data.canWrite && (live || m.status === 'PENDING') && <Button onClick={() => void confirm('cancel')}>{t('orgMessages.cancel')}</Button>}
        {data.canWrite && !live && m.status !== 'PENDING' && (
          <Button danger onClick={() => void confirm('delete')}>
            {t('orgMessages.delete')}
          </Button>
        )}
      </Space>
      <Typography.Paragraph>
        <Tag color={color[m.status]}>{t(`orgMessages.state.${m.status}`)}</Tag>
        {m.urgent && <Tag>{t('orgMessages.urgent')}</Tag>}
      </Typography.Paragraph>
      {(['en', 'vi'] as const).filter((l) => m.title[l]).map((l) => (
        <div key={l} lang={l} className="ba-gap">
          <Typography.Title level={3} className="ba-h3">
            {m.title[l]}
          </Typography.Title>
          <Typography.Paragraph className="ba-pre">{m.body[l]}</Typography.Paragraph>
          {m.buttonUrl && (
            <div>
              <Typography.Link href={m.buttonUrl} target="_blank" rel="noopener noreferrer">
                {m.buttonText[l] ?? m.buttonUrl}
              </Typography.Link>
            </div>
          )}
        </div>
      ))}
      <Facts items={rows.map(([label, children]) => ({ key: label, label, children }))} />
      <Typography.Title level={3} className="ba-h3">
        {t('orgMessages.activity')}
      </Typography.Title>
      <Typography.Paragraph>{t('orgMessages.totals', { shown: count(m.shown), clicked: count(m.clicked), dismissed: count(m.dismissed) })}</Typography.Paragraph>
      <Loaded query={days}>
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('orgMessages.activity')}>
        <Table<OrgMessageDay>
          size="small"
          rowKey={(r) => r.date + r.product}
          loading={days.isPending}
          dataSource={days.data ?? []}
          pagination={{ pageSize: 14, hideOnSinglePage: true, showSizeChanger: false }}
          locale={{ emptyText: t('orgMessages.noActivity') }}
          columns={[
            { title: t('orgMessages.day'), dataIndex: 'date', render: (v: string) => formatDate(v, me.locale, 'UTC') },
            { title: t('orgMessages.product'), dataIndex: 'product', render: (p: string) => t(`systems.${p}`) },
            { title: t('orgMessages.shown'), dataIndex: 'shown', render: count },
            { title: t('orgMessages.clicked'), dataIndex: 'clicked', render: count },
            { title: t('orgMessages.dismissed'), dataIndex: 'dismissed', render: count },
          ]}
        />
      </div>
      </Loaded>
      <Modal
        open={deciding !== null}
        title={t(deciding === 'reject' ? 'orgMessages.rejectTitle' : 'orgMessages.approveTitle', { name })}
        okText={t(deciding === 'reject' ? 'orgMessages.reject' : 'orgMessages.approve')}
        cancelText={t('home.cancel')}
        confirmLoading={busy}
        onCancel={() => setDeciding(null)}
        onOk={() =>
          onMove(deciding ?? 'approve', note).then((done) => {
            if (!done) return;
            setDeciding(null);
            setNote('');
          })
        }
      >
        <label htmlFor="ba-org-message-note">{t('orgMessages.noteOptional')}</label>
        <Input.TextArea id="ba-org-message-note" rows={3} maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </Modal>
    </Drawer>
  );
}
