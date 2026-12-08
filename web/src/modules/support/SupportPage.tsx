import { useState } from 'react';
import { App, Button, Drawer, Form, Input, List, Segmented, Select, Space, Table, Tag, Typography } from 'antd';
import { DownloadOutlined, PlusOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import { can, type Me } from '../../api/me';
import { useSuggestions, useSupportActions, useSupportList, type SupportContact, type SupportRequest } from '../../api/service';
import { ErrorView } from '../../components/Pages';
import { errorText } from '../../components/Gated';
import { formatDateTime } from '../../lib/format';
import { SupportThread, supportStatusColor } from './SupportThread';

const services = ['ID', 'MAIL', 'CHAT', 'DRIVE', 'OFFICE', 'SITE', 'ADMIN', 'OTHER'];

interface NewRequest {
  title: string;
  description: string;
  service: string;
  severity: string;
  contact: SupportContact;
}

/** Support requests of the organization (spec 6.10). */
export function SupportPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { id } = useParams();
  const [status, setStatus] = useState('open');
  // Service request history (A-091): who opened it, and the same rows as CSV.
  const [mine, setMine] = useState(false);
  const filter = { status, ...(mine ? { mine: 'true' } : {}) };
  const [creating, setCreating] = useState(false);
  const list = useSupportList(false, filter);
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.support')}
      </Typography.Title>
      <Space className="ba-toolbar" wrap>
        {can(me, 'SupportWrite') && (
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreating(true)}>
            {t('support.new')}
          </Button>
        )}
        <Segmented
          aria-label={t('support.createdBy')}
          value={mine ? 'me' : 'anyone'}
          onChange={(v) => setMine(v === 'me')}
          options={['anyone', 'me'].map((k) => ({ value: k, label: t(`support.createdBy_${k}`) }))}
        />
        <Button icon={<DownloadOutlined />} href={`/api/support/requests/export?${new URLSearchParams(filter).toString()}`}>
          {t('support.export')}
        </Button>
      </Space>
      {/* Segmented, not Tabs: Tabs add an overflow button inside the tablist on a narrow screen (axe). */}
      <Segmented className="ba-gap" aria-label={t('support.filterLabel')} value={status} onChange={(v) => setStatus(v)} options={['open', 'closed', 'all'].map((k) => ({ value: k, label: t(`support.filter.${k}`) }))} />
      {list.isError && <ErrorView error={list.error} onRetry={() => void list.refetch()} />}
      <SupportTable me={me} rows={list.data ?? []} loading={list.isFetching} onOpen={(r) => navigate(`/support/${r.id}`)} />
      {id && <SupportThread me={me} id={id} operator={false} onClose={() => navigate('/support')} />}
      {creating && <NewRequestDrawer me={me} onClose={() => setCreating(false)} onCreated={(r) => navigate(`/support/${r.id}`)} />}
    </div>
  );
}

export function SupportTable({ me, rows, loading, onOpen, operator }: { me: Me; rows: SupportRequest[]; loading: boolean; onOpen: (r: SupportRequest) => void; operator?: boolean }) {
  const { t } = useTranslation();
  return (
    <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
    <Table<SupportRequest>
      rowKey="id"
      loading={loading}
      dataSource={rows}
      columns={[
        { title: t('support.col.number'), dataIndex: 'number' },
        {
          title: t('support.col.title'),
          dataIndex: 'title',
          render: (v: string, r) => (
            <Button type="link" className="ba-link-cell" onClick={() => onOpen(r)}>
              {v}
            </Button>
          ),
        },
        ...(operator ? [{ title: t('support.tenant'), key: 'tenant', render: (_: unknown, r: SupportRequest) => r.tenantName ?? r.tenantId }] : []),
        { title: t('support.severity'), dataIndex: 'severity' },
        {
          title: t('support.statusLabel'),
          dataIndex: 'status',
          render: (v: string, r) => (
            <Space>
              <Tag color={supportStatusColor[v]}>{t(`support.status.${v}`)}</Tag>
              {r.overdue && <Tag color="error">{t('support.overdue')}</Tag>}
            </Space>
          ),
        },
        { title: t('support.created'), dataIndex: 'createdAt', render: (v: string) => formatDateTime(v, me.locale, me.timeZone) },
      ]}
    />
    </div>
  );
}

function NewRequestDrawer({ me, onClose, onCreated }: { me: Me; onClose: () => void; onCreated: (r: SupportRequest) => void }) {
  const { t } = useTranslation();
  return (
    <Drawer open size={640} title={t('support.new')} onClose={onClose} destroyOnHidden>
      <NewRequestForm
        me={me}
        onCreated={(r) => {
          onClose();
          onCreated(r);
        }}
      />
    </Drawer>
  );
}

/** The new support request form: on the Support page and in the Help & support panel of every page (A-006). */
export function NewRequestForm({ me, onCreated }: { me: Me; onCreated: (r: SupportRequest) => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const actions = useSupportActions(false);
  const [form] = Form.useForm<NewRequest>();
  const title = Form.useWatch('title', form) ?? '';
  const suggestions = useSuggestions(title);
  const submit = (v: NewRequest) =>
    actions.create.mutateAsync(v).then(
      (r) => {
        void message.success(t('support.created_number', { number: r.number }));
        onCreated(r);
      },
      (e: unknown) => void message.error(errorText(t, e)),
    );
  return (
      <Form<NewRequest>
        form={form}
        layout="vertical"
        initialValues={{ severity: 'C', service: 'MAIL', contact: { name: me.displayName ?? '', email: me.email ?? '', preferredLanguage: me.locale.startsWith('vi') ? 'vi' : 'en' } }}
        onFinish={(v) => void submit(v)}
      >
        <Form.Item name="title" label={t('support.col.title')} rules={[{ required: true, message: t('users.required') }]}>
          <Input maxLength={200} />
        </Form.Item>
        {(suggestions.data ?? []).length > 0 && (
          <List
            size="small"
            bordered
            className="ba-gap"
            header={t('support.suggestions')}
            dataSource={suggestions.data}
            renderItem={(p) => (
              <List.Item>
                <Typography.Link href={`/messages/${p.id}`} target="_blank" rel="noopener noreferrer">
                  {p.title}
                </Typography.Link>
              </List.Item>
            )}
          />
        )}
        <Form.Item name="description" label={t('support.description')} rules={[{ required: true, message: t('users.required') }]}>
          <Input.TextArea rows={6} maxLength={10000} />
        </Form.Item>
        <Form.Item name="service" label={t('support.service')}>
          <Select options={services.map((s) => ({ value: s, label: t(`systems.${s}`) }))} />
        </Form.Item>
        <Form.Item name="severity" label={t('support.severity')} extra={t('support.severityHelp')}>
          <Select options={['A', 'B', 'C'].map((s) => ({ value: s, label: t(`support.severities.${s}`) }))} />
        </Form.Item>
        <Form.Item name={['contact', 'name']} label={t('billing.contactName')} rules={[{ required: true, message: t('users.required') }]}>
          <Input maxLength={200} />
        </Form.Item>
        <Form.Item name={['contact', 'email']} label={t('billing.contactEmail')} rules={[{ required: true, type: 'email', message: t('error.contact_email_invalid') }]}>
          <Input maxLength={320} />
        </Form.Item>
        <Form.Item name={['contact', 'phone']} label={t('billing.contactPhone')}>
          <Input maxLength={40} />
        </Form.Item>
        <Form.Item name={['contact', 'preferredLanguage']} label={t('support.language')}>
          <Select options={['en', 'vi'].map((l) => ({ value: l, label: l.toUpperCase() }))} />
        </Form.Item>
        <Typography.Paragraph type="secondary">{t('support.attachLater')}</Typography.Paragraph>
        <Button type="primary" htmlType="submit" loading={actions.create.isPending}>
          {t('support.submit')}
        </Button>
      </Form>
  );
}
