import { useState } from 'react';
import { App, Button, Drawer, Form, Input, Modal, Select, Space, Spin, Segmented, Switch, Table, Tag, Typography } from 'antd';
import { StarFilled, StarOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import type { Me } from '../../api/me';
import { useDigestPrefs, usePost, usePostActions, usePosts, useSaveDigestPrefs, type Post } from '../../api/service';
import { ErrorView } from '../../components/Pages';
import { errorText } from '../../components/Gated';
import { useLabelledSelection } from '../../components/labelledSelection';
import { formatDate, formatDateTime } from '../../lib/format';

const views = ['inbox', 'unread', 'favorites', 'archived', 'all'];
const categories = ['PlanForChange', 'StayInformed', 'PreventOrFix'];
const tags = ['MAJOR_UPDATE', 'ADMIN_IMPACT', 'USER_IMPACT', 'DATA_PRIVACY', 'FEATURE_UPDATE', 'RETIREMENT'];
const services = ['ID', 'MAIL', 'CHAT', 'DRIVE', 'OFFICE', 'SITE', 'ADMIN'];

/** Message center (spec 6.8). */
export function MessagesPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const navigate = useNavigate();
  const { id } = useParams();
  const [f, setF] = useState({ view: 'inbox', service: '', category: '', tag: '', q: '', skip: 0, relevance: '', timing: '' });
  const [selected, setSelected] = useState<string[]>([]);
  const [prefsOpen, setPrefsOpen] = useState(false);
  const posts = usePosts(f);
  const selection = useLabelledSelection(posts.data?.items ?? [], (p) => p.id, (p) => p.title, selected, setSelected);
  const actions = usePostActions();
  const set = (patch: Partial<typeof f>) => setF({ ...f, ...patch, skip: 0 });
  const bulk = (b: { read?: boolean; archived?: boolean }) =>
    actions.state.mutateAsync({ ids: selected, ...b }).then(
      () => setSelected([]),
      (e: unknown) => void message.error(errorText(t, e)),
    );
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.health.messages')}
      </Typography.Title>
      {/* Segmented, not Tabs: Tabs add an overflow button inside the tablist on a phone, which screen readers cannot use (axe). */}
      <Segmented
        className="ba-gap"
        aria-label={t('messages.viewLabel')}
        value={f.view}
        onChange={(v) => set({ view: v })}
        options={views.map((v) => ({ value: v, label: v === 'unread' && posts.data ? `${t(`messages.view.${v}`)} (${posts.data.unread})` : t(`messages.view.${v}`) }))}
      />
      <Space wrap className="ba-toolbar">
        <Input.Search allowClear className="ba-search-inline" placeholder={t('messages.search')} aria-label={t('messages.search')} onSearch={(v) => set({ q: v.trim() })} />
        <Select allowClear className="ba-domain-select" placeholder={t('messages.service')} aria-label={t('messages.service')} value={f.service || undefined} onChange={(v?: string) => set({ service: v ?? '' })}
          options={services.map((s) => ({ value: s, label: t(`systems.${s}`) }))} />
        <Select allowClear className="ba-domain-select" placeholder={t('messages.category')} aria-label={t('messages.category')} value={f.category || undefined} onChange={(v?: string) => set({ category: v ?? '' })}
          options={categories.map((c) => ({ value: c, label: t(`messages.categories.${c}`) }))} />
        <Select allowClear className="ba-domain-select" placeholder={t('messages.tag')} aria-label={t('messages.tag')} value={f.tag || undefined} onChange={(v?: string) => set({ tag: v ?? '' })}
          options={tags.map((c) => ({ value: c, label: t(`messages.tags.${c}`) }))} />
        <Select allowClear className="ba-domain-select" placeholder={t('messages.relevance.label')} aria-label={t('messages.relevance.label')} value={f.relevance || undefined} onChange={(v?: string) => set({ relevance: v ?? '' })}
          options={['high', 'medium', 'low'].map((c) => ({ value: c, label: t(`messages.relevance.${c}`) }))} />
        <Select allowClear className="ba-domain-select" placeholder={t('messages.timing.label')} aria-label={t('messages.timing.label')} value={f.timing || undefined} onChange={(v?: string) => set({ timing: v ?? '' })}
          options={['overdue', 'soon', 'later', 'none'].map((c) => ({ value: c, label: t(`messages.timing.${c}`) }))} />
        <Button onClick={() => setPrefsOpen(true)}>{t('messages.prefs')}</Button>
      </Space>
      {selected.length > 0 && (
        <Space wrap className="ba-toolbar">
          <Button onClick={() => void bulk({ read: true })}>{t('messages.markRead')}</Button>
          <Button onClick={() => void bulk({ read: false })}>{t('messages.markUnread')}</Button>
          {f.view === 'archived' ? <Button onClick={() => void bulk({ archived: false })}>{t('messages.unarchive')}</Button> : <Button onClick={() => void bulk({ archived: true })}>{t('messages.archive')}</Button>}
        </Space>
      )}
      {posts.isError && <ErrorView error={posts.error} onRetry={() => void posts.refetch()} />}
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
      <Table<Post>
        rowKey="id"
        loading={posts.isFetching}
        dataSource={posts.data?.items ?? []}
        rowSelection={selection}
        pagination={{ current: f.skip / 50 + 1, pageSize: 50, total: posts.data?.total ?? 0, onChange: (p) => setF({ ...f, skip: (p - 1) * 50 }), showSizeChanger: false }}
        columns={[
          {
            title: t('messages.col.title'),
            dataIndex: 'title',
            render: (v: string, r) => (
              <Button type="link" className={r.read ? 'ba-link-cell' : 'ba-link-cell ba-unread'} onClick={() => navigate(`/messages/${r.id}`)}>
                {v}
              </Button>
            ),
          },
          { title: t('messages.col.services'), dataIndex: 'services', render: (v: string[]) => v.map((s) => <Tag key={s}>{t(`systems.${s}`)}</Tag>) },
          { title: t('messages.col.category'), dataIndex: 'category', render: (v: string) => t(`messages.categories.${v}`) },
          { title: t('messages.col.actBy'), dataIndex: 'actBy', render: (v: string | null) => (v ? formatDate(v, me.locale, me.timeZone) : '') },
          { title: t('messages.col.published'), dataIndex: 'publishedAt', render: (v: string) => formatDate(v, me.locale, me.timeZone) },
        ]}
      />
      </div>
      {id && <PostDrawer me={me} id={id} onClose={() => navigate('/messages')} />}
      {prefsOpen && <DigestPrefsModal onClose={() => setPrefsOpen(false)} />}
    </div>
  );
}

function PostDrawer({ me, id, onClose }: { me: Me; id: string; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const post = usePost(id);
  const actions = usePostActions();
  const [share, setShare] = useState(false);
  const [form] = Form.useForm<{ emails: string[]; note?: string }>();
  const p = post.data;
  const act = (b: { archived?: boolean; favorite?: boolean }) =>
    actions.state.mutateAsync({ ids: [id], ...b }).then(
      () => post.refetch(),
      (e: unknown) => message.error(errorText(t, e)),
    );
  return (
    <Drawer open size={720} onClose={onClose} title={p?.title ?? t('app.loading')}>
      {post.isPending && <Spin />}
      {post.isError && <ErrorView error={post.error} />}
      {p && (
        <Space orientation="vertical" className="ba-full">
          <Space wrap>
            <Button icon={p.favorite ? <StarFilled /> : <StarOutlined />} aria-pressed={p.favorite} onClick={() => void act({ favorite: !p.favorite })}>
              {t('messages.favorite')}
            </Button>
            <Button onClick={() => void act({ archived: !p.archived })}>{t(p.archived ? 'messages.unarchive' : 'messages.archive')}</Button>
            <Button onClick={() => setShare(true)}>{t('messages.share')}</Button>
          </Space>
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
          <Typography.Paragraph className="ba-pre">{p.body}</Typography.Paragraph>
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
            actions.share.mutateAsync({ id, emails: v.emails, note: v.note }).then(
              () => {
                setShare(false);
                void message.success(t('messages.shared'));
              },
              (e: unknown) => void message.error(errorText(t, e)),
            ),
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
        </Form>
      </Modal>
    </Drawer>
  );
}

function DigestPrefsModal({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const prefs = useDigestPrefs();
  const save = useSaveDigestPrefs();
  const [form] = Form.useForm<{ frequency: string; services: string[]; extraEmails: string[]; incidentEmails: boolean }>();
  const p = prefs.data;
  return (
    <Modal
      open
      title={t('messages.prefs')}
      okText={t('common.save')}
      cancelText={t('home.cancel')}
      confirmLoading={save.isPending}
      onCancel={onClose}
      onOk={() =>
        form.validateFields().then((v) =>
          save.mutateAsync(v).then(
            () => onClose(),
            (e: unknown) => void message.error(errorText(t, e)),
          ),
        )
      }
    >
      {!p ? (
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
