import { useEffect, useState } from 'react';
import { App, Button, Checkbox, DatePicker, Drawer, Form, Input, Modal, Popover, Select, Space, Spin, Segmented, Switch, Table, Tag, Typography, type TableColumnsType } from 'antd';
import type { Dayjs } from 'dayjs';
import { BellOutlined, DownOutlined, InboxOutlined, LinkOutlined, ShareAltOutlined, SettingOutlined, StarFilled, StarOutlined, UpOutlined } from '@ant-design/icons';
import { useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import { can, type Me } from '../../api/me';
import { useMonthlyActiveUsers } from '../../api/insights';
import { useDigestPrefs, usePost, usePostActions, usePosts, useSaveDigestPrefs, type Post } from '../../api/service';
import { Loaded } from '../../components/Loaded';
import { ErrorView } from '../../components/Pages';
import { errorText } from '../../components/Gated';
import { Fact, Facts } from '../../components/Facts';
import { useLabelledSelection } from '../../components/labelledSelection';
import { formatDate, formatDateTime, formatNumber } from '../../lib/format';
import { keep } from '../../lib/hiddenColumns';
import { savedColumns } from '../../lib/savedColumns';
import { fromWall, toWall } from '../../lib/zonedPicker';

const views = ['inbox', 'unread', 'favorites', 'archived', 'all'];
const categories = ['PlanForChange', 'StayInformed', 'PreventOrFix'];
const tags = ['MAJOR_UPDATE', 'ADMIN_IMPACT', 'USER_IMPACT', 'DATA_PRIVACY', 'NEW_FEATURE', 'FEATURE_UPDATE', 'DEFERRED_FEATURE', 'RETIREMENT'];
const services = ['ID', 'MAIL', 'CHAT', 'DRIVE', 'OFFICE', 'SITE', 'ADMIN'];
/** Columns an admin may show or hide (docs/11 M-282, M-284), in the order of the Microsoft 365 admin center, kept in this browser; the title always shows. */
const optionalColumns = ['services', 'updated', 'messageId', 'actBy', 'relevance', 'rollout', 'tags', 'category', 'published', 'state'] as const;
type OptionalColumn = (typeof optionalColumns)[number];
const COLUMNS_KEY = 'ba-message-columns';
const defaultColumns: OptionalColumn[] = ['services', 'updated', 'messageId', 'actBy', 'rollout'];
/** Columns the server sorts by; the others say something per admin or per organization. */
const sortable = ['title', 'category', 'actBy', 'rollout', 'published', 'updated'];
/** Short message ID shown and searched like the Microsoft 365 "MC" numbers: the first 8 characters of the post id. */
export const messageId = (id: string) => `MC${id.replace(/-/g, '').slice(0, 8).toUpperCase()}`;

/** Message center (spec 6.8). */
export function MessagesPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const { id } = useParams();
  const [f, setF] = useState({ view: 'inbox', service: '', category: '', tag: '', q: '', skip: 0, relevance: '', timing: '', rollout: '', from: '', to: '', sort: '', descending: false });
  const [selected, setSelected] = useState<string[]>([]);
  const [prefsOpen, setPrefsOpen] = useState(false);
  const [columns, setColumns] = useState<OptionalColumn[]>(() => savedColumns(COLUMNS_KEY, optionalColumns, defaultColumns));
  const posts = usePosts({ ...f, withRelevance: columns.includes('relevance') });
  const selection = useLabelledSelection(posts.data?.items ?? [], (p) => p.id, (p) => p.title, selected, setSelected);
  // Archiving the last posts of the last page leaves that page empty: show the one before it.
  const total = posts.data?.total;
  const beyond = !posts.isFetching && total !== undefined && f.skip > 0 && f.skip >= total;
  useEffect(() => {
    if (beyond) setF((was) => ({ ...was, skip: Math.max(0, Math.ceil(total / 50) - 1) * 50 }));
  }, [beyond, total]);
  const actions = usePostActions();
  const [timingChoice, setTimingChoice] = useState('');
  const [range, setRange] = useState<[Dayjs, Dayjs] | null>(null);
  // This week, this month, next month and custom dates are periods; the others say how close the act-by date is.
  const setTiming = (v = '') => {
    const now = toWall(new Date(), me.timeZone);
    const period = v === 'week' ? ([now.startOf('week'), 'week'] as const) : v === 'month' ? ([now.startOf('month'), 'month'] as const) : v === 'nextMonth' ? ([now.startOf('month').add(1, 'month'), 'month'] as const) : null;
    setTimingChoice(v);
    setRange(null);
    set({ timing: period || v === 'custom' ? '' : v, from: period ? fromWall(period[0], me.timeZone) : '', to: period ? fromWall(period[0].add(1, period[1]), me.timeZone) : '' });
  };
  // Opening a post marks it read at the server: the list and the bell say so once the pane is closed (not before: "Unread" keeps its place for the next one).
  const closePost = () => {
    void qc.invalidateQueries({ queryKey: ['posts'] });
    void qc.invalidateQueries({ queryKey: ['notifications'] });
    navigate('/messages');
  };
  // What is chosen is what is on screen: another list starts without a choice.
  const show = (next: typeof f) => {
    setSelected([]);
    setF(next);
  };
  const set = (patch: Partial<typeof f>) => show({ ...f, ...patch, skip: 0 });
  const bulk = (b: { read?: boolean; archived?: boolean }) =>
    actions.state.mutateAsync({ ids: selected, ...b }).then(
      () => setSelected([]),
      (e: unknown) => void message.error(errorText(t, e)),
    );
  const sorter = (key: string) => (sortable.includes(key) ? { sorter: true, sortOrder: f.sort === key ? (f.descending ? ('descend' as const) : ('ascend' as const)) : null } : {});
  const optional: Record<OptionalColumn, TableColumnsType<Post>[number]> = {
    messageId: { title: t('messages.col.messageId'), key: 'messageId', render: (_, r) => messageId(r.id) },
    services: { title: t('messages.col.services'), dataIndex: 'services', render: (v: string[]) => v.map((s) => <Tag key={s}>{t(`systems.${s}`)}</Tag>) },
    tags: { title: t('messages.col.tags'), dataIndex: 'tags', render: (v: string[]) => v.map((x) => <Tag key={x}>{t(`messages.tags.${x}`)}</Tag>) },
    category: { title: t('messages.col.category'), dataIndex: 'category', render: (v: string) => t(`messages.categories.${v}`) },
    actBy: { title: t('messages.col.actBy'), dataIndex: 'actBy', render: (v: string | null) => (v ? formatDate(v, me.locale, me.timeZone) : '') },
    published: { title: t('messages.col.published'), dataIndex: 'publishedAt', render: (v: string) => formatDate(v, me.locale, me.timeZone) },
    rollout: { title: t('messages.col.rollout'), dataIndex: 'rollout', render: (v: string | null) => (v ? t(`messages.rollout.${v}`) : '') },
    relevance: { title: t('messages.col.relevance'), dataIndex: 'relevance', render: (v: string | null) => (v ? t(`messages.relevanceShort.${v}`) : '') },
    updated: { title: t('messages.col.updated'), dataIndex: 'updatedAt', render: (v: string) => formatDate(v, me.locale, me.timeZone) },
    state: {
      title: t('messages.col.state'),
      key: 'state',
      render: (_, r) => [r.read ? t('messages.state.read') : t('messages.state.unread'), r.favorite ? t('messages.state.favorite') : null, r.archived ? t('messages.state.archived') : null].filter(Boolean).join(' · '),
    },
  };
  const tableColumns: TableColumnsType<Post> = [
    {
      title: t('messages.col.title'),
      key: 'title',
      dataIndex: 'title',
      ...sorter('title'),
      render: (v: string, r) => (
        <Button type="link" className={r.read ? 'ba-link-cell' : 'ba-link-cell ba-unread'} onClick={() => navigate(`/messages/${r.id}`)}>
          {v}
        </Button>
      ),
    },
    {
      key: 'favorite',
      width: 48,
      // The heading of a column of buttons is read, not seen.
      title: <span className="ba-visually-hidden">{t('messages.favorite')}</span>,
      render: (_, r) => (
        <Button
          type="text"
          size="small"
          icon={r.favorite ? <StarFilled /> : <StarOutlined />}
          aria-label={t(r.favorite ? 'messages.favoriteRemove' : 'messages.favoriteAdd', { title: r.title })}
          onClick={() => void actions.state.mutateAsync({ ids: [r.id], favorite: !r.favorite }).catch((e: unknown) => void message.error(errorText(t, e)))}
        />
      ),
    },
    ...optionalColumns.filter((c) => columns.includes(c)).map((c) => ({ ...optional[c], key: c, ...sorter(c) })),
  ];
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.health.messages')}
      </Typography.Title>
      {/* Segmented, not Tabs: Tabs add an overflow button inside the tablist on a phone, which screen readers cannot use (axe). */}
      <Segmented
        className="ba-gap ba-pivot"
        aria-label={t('messages.viewLabel')}
        value={f.view}
        onChange={(v) => set({ view: v })}
        options={views.map((v) => ({ value: v, label: v === 'unread' && posts.data ? `${t(`messages.view.${v}`)} (${posts.data.unread})` : t(`messages.view.${v}`) }))}
      />
      <div className="ba-command-row">
      <Space wrap size={4} className="ba-toolbar ba-commands">
        <Button icon={<BellOutlined />} onClick={() => setPrefsOpen(true)}>{t('messages.prefs')}</Button>
      </Space>
        <Space wrap size={4} className="ba-commands">
        <Popover
          trigger="click"
          title={t('messages.columns')}
          content={
            <Checkbox.Group
              className="ba-vertical"
              value={columns}
              onChange={(v) => {
                const next = optionalColumns.filter((c) => (v as string[]).includes(c));
                setColumns(next);
                keep(COLUMNS_KEY, next);
              }}
              options={optionalColumns.map((c) => ({ value: c, label: t(`messages.col.${c}`) }))}
            />
          }
        >
          <Button icon={<SettingOutlined />}>{t('messages.columns')}</Button>
        </Popover>
        <Input.Search allowClear className="ba-search-inline" placeholder={t('messages.search')} aria-label={t('messages.search')} onSearch={(v) => set({ q: v.trim() })} />
        </Space>
      </div>
      <Space wrap className="ba-toolbar">
        <Select allowClear className="ba-domain-select" placeholder={t('messages.service')} aria-label={t('messages.service')} value={f.service || undefined} onChange={(v?: string) => set({ service: v ?? '' })}
          options={services.map((s) => ({ value: s, label: t(`systems.${s}`) }))} />
        <Select allowClear className="ba-domain-select" placeholder={t('messages.category')} aria-label={t('messages.category')} value={f.category || undefined} onChange={(v?: string) => set({ category: v ?? '' })}
          options={categories.map((c) => ({ value: c, label: t(`messages.categories.${c}`) }))} />
        <Select allowClear className="ba-domain-select" placeholder={t('messages.tag')} aria-label={t('messages.tag')} value={f.tag || undefined} onChange={(v?: string) => set({ tag: v ?? '' })}
          options={tags.map((c) => ({ value: c, label: t(`messages.tags.${c}`) }))} />
        <Select allowClear className="ba-domain-select" placeholder={t('messages.relevance.label')} aria-label={t('messages.relevance.label')} value={f.relevance || undefined} onChange={(v?: string) => set({ relevance: v ?? '' })}
          options={['high', 'medium', 'low'].map((c) => ({ value: c, label: t(`messages.relevance.${c}`) }))} />
        <Select allowClear className="ba-domain-select" placeholder={t('messages.timing.label')} aria-label={t('messages.timing.label')} value={timingChoice || undefined} onChange={setTiming}
          options={['week', 'month', 'nextMonth', 'custom', 'overdue', 'soon', 'later', 'none'].map((c) => ({ value: c, label: t(`messages.timing.${c}`) }))} />
        {timingChoice === 'custom' && (
          <DatePicker.RangePicker
            aria-label={t('messages.timing.custom')}
            value={range}
            onChange={(v) => {
              const next = v?.[0] && v[1] ? ([v[0], v[1]] as [Dayjs, Dayjs]) : null;
              setRange(next);
              set({ from: next ? fromWall(next[0].startOf('day'), me.timeZone) : '', to: next ? fromWall(next[1].add(1, 'day').startOf('day'), me.timeZone) : '' });
            }}
          />
        )}
        <Select allowClear className="ba-domain-select" placeholder={t('messages.col.rollout')} aria-label={t('messages.col.rollout')} value={f.rollout || undefined} onChange={(v?: string) => set({ rollout: v ?? '' })}
          options={['Scheduled', 'RollingOut', 'Launched'].map((c) => ({ value: c, label: t(`messages.rollout.${c}`) }))} />
      </Space>
      {selected.length > 0 && (
        <Space wrap className="ba-toolbar ba-commands">
          <Button onClick={() => void bulk({ read: true })}>{t('messages.markRead')}</Button>
          <Button onClick={() => void bulk({ read: false })}>{t('messages.markUnread')}</Button>
          {f.view === 'archived' ? <Button onClick={() => void bulk({ archived: false })}>{t('messages.unarchive')}</Button> : <Button onClick={() => void bulk({ archived: true })}>{t('messages.archive')}</Button>}
        </Space>
      )}
      <Loaded query={posts}>
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
      <Table<Post>
        rowKey="id"
        loading={posts.isFetching}
        dataSource={posts.data?.items ?? []}
        rowSelection={selection}
        pagination={{ current: f.skip / 50 + 1, pageSize: 50, total: posts.data?.total ?? 0, showSizeChanger: false }}
        onChange={(page, _filters, sorting, extra) => {
          const s = Array.isArray(sorting) ? sorting[0] : sorting;
          if (extra.action === 'sort') set({ sort: s?.order ? String(s.columnKey) : '', descending: s?.order === 'descend' });
          else show({ ...f, skip: ((page.current ?? 1) - 1) * 50 });
        }}
        columns={tableColumns}
      />
      </div>
      </Loaded>
      {id && <PostDrawer key={id} me={me} id={id} list={(posts.data?.items ?? []).map((p) => p.id)} onGo={(to) => navigate(`/messages/${to}`)} onClose={closePost} />}
      {prefsOpen && <DigestPrefsModal onClose={() => setPrefsOpen(false)} />}
    </div>
  );
}

function PostDrawer({ me, id, list, onGo, onClose }: { me: Me; id: string; list: string[]; onGo: (id: string) => void; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const post = usePost(id);
  const actions = usePostActions();
  const [share, setShare] = useState(false);
  const [form] = Form.useForm<{ emails: string[]; note?: string; copyToMe?: boolean }>();
  const p = post.data;
  const monthly = useMonthlyActiveUsers(can(me, 'ReportsRead'));
  const active = (monthly.data ?? []).filter((a) => p?.services.includes(a.product));
  const at = list.indexOf(id);
  const day = (v: string) => formatDate(v, me.locale, me.timeZone);
  const act = (b: { archived?: boolean; favorite?: boolean }) =>
    actions.state.mutateAsync({ ids: [id], ...b }).then(
      () => post.refetch(),
      (e: unknown) => message.error(errorText(t, e)),
    );
  return (
    <Drawer
      open
      size={720}
      onClose={onClose}
      title={p?.title ?? t(post.isError ? 'error.title' : 'app.loading')}
      extra={
        at >= 0 && (
          <Space>
            <Button type="text" icon={<UpOutlined />} aria-label={t('messages.previous')} disabled={at === 0} onClick={() => onGo(list[at - 1]!)} />
            <Button type="text" icon={<DownOutlined />} aria-label={t('messages.next')} disabled={at === list.length - 1} onClick={() => onGo(list[at + 1]!)} />
          </Space>
        )
      }
    >
      {post.isPending && <Spin />}
      {post.isError && <ErrorView error={post.error} onRetry={() => void post.refetch()} />}
      {p && (
        <Space orientation="vertical" className="ba-full">
          <div className="ba-command-row">
          <Space wrap className="ba-commands">
            <Button icon={p.favorite ? <StarFilled /> : <StarOutlined />} aria-pressed={p.favorite} onClick={() => void act({ favorite: !p.favorite })}>
              {t('messages.favorite')}
            </Button>
            <Button icon={<InboxOutlined />} onClick={() => void act({ archived: !p.archived })}>{t(p.archived ? 'messages.unarchive' : 'messages.archive')}</Button>
            <Button icon={<ShareAltOutlined />} onClick={() => setShare(true)}>{t('messages.share')}</Button>
            <Button
              icon={<LinkOutlined />}
              onClick={() =>
                void navigator.clipboard.writeText(`${window.location.origin}/messages/${id}`).then(
                  () => message.success(t('messages.linkCopied')),
                  () => message.error(t('messages.linkNotCopied')),
                )
              }
            >
              {t('messages.copyLink')}
            </Button>
            {/* Opening a post marks it read, so the pane closes once it is unread again. */}
            <Button onClick={() => void actions.state.mutateAsync({ ids: [id], read: false }).then(onClose, (e: unknown) => message.error(errorText(t, e)))}>{t('messages.markUnread')}</Button>
          </Space>
          </div>
          <Space wrap>
            <Tag>{t(`messages.categories.${p.category}`)}</Tag>
            {p.tags.map((x) => (
              <Tag key={x}>{t(`messages.tags.${x}`)}</Tag>
            ))}
            {p.services.map((s) => (
              <Tag key={s}>{t(`systems.${s}`)}</Tag>
            ))}
          </Space>
          <Typography.Text type="secondary">
            {formatDateTime(p.publishedAt, me.locale, me.timeZone)}
            {p.actBy && ` · ${t('messages.actByDate', { date: formatDate(p.actBy, me.locale, me.timeZone) })}`}
          </Typography.Text>
          <Facts>
            {p.rollout && (
              <Fact label={t('messages.col.rollout')}>
                {t(`messages.rollout.${p.rollout}`)}
                {p.rolloutStartAt && ` · ${p.rolloutEndAt ? t('messages.rolloutRange', { from: day(p.rolloutStartAt), to: day(p.rolloutEndAt) }) : day(p.rolloutStartAt)}`}
              </Fact>
            )}
            <Fact label={t('messages.col.updated')}>{day(p.updatedAt)}</Fact>
            {active.length > 0 && <Fact label={t('messages.monthlyActive')}>{active.map((a) => `${t(`systems.${a.product}`, { defaultValue: a.name })}: ${formatNumber(a.users, me.locale)}`).join(' · ')}</Fact>}
          </Facts>
          <Typography.Paragraph className="ba-pre">{p.body}</Typography.Paragraph>
          <Typography.Text type="secondary">{t('messages.col.messageId')}: {messageId(p.id)}</Typography.Text>
          <PostFeedback key={p.id} post={p} />
        </Space>
      )}
      <Modal
        open={share}
        title={t('messages.share')}
        okText={t('messages.send')}
        cancelText={t('home.cancel')}
        confirmLoading={actions.share.isPending}
        onCancel={() => setShare(false)}
        onOk={() =>
          form.validateFields().then((v) =>
            actions.share.mutateAsync({ id, emails: v.emails, note: v.note, copyToMe: v.copyToMe }).then(
              () => {
                setShare(false);
                form.resetFields();
                void message.success(t('messages.shared'));
              },
              (e: unknown) => void message.error(errorText(t, e)),
            ),
            () => undefined,
          )
        }
      >
        <Form form={form} layout="vertical">
          <Form.Item name="emails" label={t('messages.shareTo')} rules={[{ required: true, message: t('users.required') }]}>
            <Select mode="tags" tokenSeparators={[',', ' ', ';']} maxCount={10} open={false} aria-label={t('messages.shareTo')} />
          </Form.Item>
          <Form.Item name="note" label={t('billing.note')}>
            <Input.TextArea rows={3} maxLength={2000} />
          </Form.Item>
          {me.email && (
            <Form.Item name="copyToMe" valuePropName="checked">
              <Checkbox>{t('messages.copyToMe', { email: me.email })}</Checkbox>
            </Form.Item>
          )}
        </Form>
      </Modal>
    </Drawer>
  );
}

/** "Was this helpful?", then "not relevant to my organization" and a comment for the service operator (docs/11 M-285). */
function PostFeedback({ post: p }: { post: Post }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const { rate } = usePostActions();
  const [notRelevant, setNotRelevant] = useState(p.notRelevant);
  const [comment, setComment] = useState(p.feedbackComment ?? '');
  const send = (v: { helpful: boolean | null; notRelevant?: boolean; comment?: string }) =>
    rate
      .mutateAsync({ id: p.id, ...v })
      .then(() => void message.success(t('messages.helpful.thanks')))
      .catch((e: unknown) => void message.error(errorText(t, e)));
  return (
    <Space orientation="vertical" className="ba-full">
      <Space wrap>
        <Typography.Text>{t('messages.helpful.question')}</Typography.Text>
        {([true, false] as const).map((v) => (
          <Button
            key={String(v)}
            aria-pressed={p.helpful === v}
            type={p.helpful === v ? 'primary' : 'default'}
            loading={rate.isPending}
            onClick={() => void send({ helpful: p.helpful === v ? null : v, notRelevant, comment })}
          >
            {t(v ? 'messages.helpful.yes' : 'messages.helpful.no')}
          </Button>
        ))}
      </Space>
      {p.helpful !== null && (
        <>
          {p.helpful === false && (
            <Checkbox checked={notRelevant} onChange={(e) => setNotRelevant(e.target.checked)}>
              {t('messages.helpful.notRelevant')}
            </Checkbox>
          )}
          <Typography.Text>{t('messages.helpful.comment')}</Typography.Text>
          <Input.TextArea aria-label={t('messages.helpful.comment')} rows={3} maxLength={1000} value={comment} onChange={(e) => setComment(e.target.value)} />
          <Button disabled={notRelevant === p.notRelevant && comment === (p.feedbackComment ?? '')} loading={rate.isPending} onClick={() => void send({ helpful: p.helpful, notRelevant, comment })}>
            {t('messages.helpful.send')}
          </Button>
        </>
      )}
    </Space>
  );
}

function DigestPrefsModal({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const prefs = useDigestPrefs();
  const save = useSaveDigestPrefs();
  const [form] = Form.useForm<{ frequency: string; services: string[]; extraEmails: string[]; incidentEmails: boolean; majorUpdateEmails: boolean; dataPrivacyEmails: boolean }>();
  const p = prefs.data;
  return (
    <Modal
      open
      title={t('messages.prefs')}
      okText={t('common.save')}
      cancelText={t('home.cancel')}
      confirmLoading={save.isPending}
      okButtonProps={{ disabled: !p }}
      onCancel={onClose}
      onOk={() =>
        form.validateFields().then((v) =>
          save.mutateAsync(v).then(
            () => onClose(),
            (e: unknown) => void message.error(errorText(t, e)),
          ),
          () => undefined,
        )
      }
    >
      {prefs.isError ? (
        <ErrorView error={prefs.error} onRetry={() => void prefs.refetch()} />
      ) : !p ? (
        <Spin />
      ) : (
        <Form form={form} layout="vertical" initialValues={p}>
          {!p.emailEnabled && <Typography.Paragraph type="warning">{t('messages.emailOff')}</Typography.Paragraph>}
          <Typography.Paragraph type="secondary">{p.email ? t('messages.sendTo', { email: p.email }) : t('error.no_email_address')}</Typography.Paragraph>
          <Form.Item name="frequency" label={t('messages.frequency')}>
            <Select options={['None', 'Daily', 'Weekly'].map((x) => ({ value: x, label: t(`messages.frequencies.${x}`) }))} />
          </Form.Item>
          <Form.Item name="services" label={t('messages.digestServices')}>
            <Select mode="multiple" allowClear options={services.map((s) => ({ value: s, label: t(`systems.${s}`) }))} />
          </Form.Item>
          <Form.Item name="majorUpdateEmails" label={t('messages.majorEmails')} valuePropName="checked">
            <Switch />
          </Form.Item>
          <Form.Item name="dataPrivacyEmails" label={t('messages.privacyEmails')} valuePropName="checked">
            <Switch />
          </Form.Item>
          <Form.Item name="extraEmails" label={t('messages.extraEmails')}>
            <Select mode="tags" tokenSeparators={[',', ' ', ';']} maxCount={10} open={false} />
          </Form.Item>
          <Form.Item name="incidentEmails" label={t('health.emailMe')} valuePropName="checked">
            <Switch />
          </Form.Item>
        </Form>
      )}
    </Modal>
  );
}
