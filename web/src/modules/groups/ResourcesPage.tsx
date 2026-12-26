import { useState } from 'react';
import { Alert, App, Button, Drawer, Form, Input, InputNumber, Select, Space, Table, Tag, Typography } from 'antd';
import { PlusOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router-dom';
import { can, type Me } from '../../api/me';
import { useCapabilities, useDomains, useUsers, type UserRow } from '../../api/users';
import { useCreateResource } from '../../api/groups';
import { Loaded } from '../../components/Loaded';
import { SourceState } from '../../components/SourceState';
import { defaultDomainOf, domainOrDefault } from '../../lib/domains';
import { validAccountName } from '../../lib/groupForms';
import { useDiscardGuard } from '../../lib/useDiscardGuard';
import { GatedButton, errorText } from '../../components/Gated';

interface ResourceForm {
  kind: string;
  displayName: string;
  userNameLocalPart: string;
  domain: string;
  capacity?: number;
  location?: string;
}

/** Shared mailboxes, rooms and equipment — BlueID resource accounts (contract 8.6, spec 6.3). */
export function ResourcesPage({ me, view = 'rooms' }: { me: Me; view?: 'rooms' | 'sharedMailboxes' }) {
  // Both routes draw this component in the same place: without a key, the page number and the open form of one carry over to the other.
  return <ResourceList key={view} me={me} view={view} />;
}

function ResourceList({ me, view }: { me: Me; view: 'rooms' | 'sharedMailboxes' }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const navigate = useNavigate();
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const list = useUsers({ view, search: '', orderBy: 'displayName', top: 50, cursor: cursors[cursors.length - 1] });
  const caps = useCapabilities();
  const domains = useDomains();
  const create = useCreateResource();
  const [open, setOpen] = useState(false);
  const [form] = Form.useForm<ResourceForm>();
  const guard = useDiscardGuard(() => {
    setOpen(false);
    // The form outlives its drawer: what was discarded must not come back.
    form.resetFields();
  });
  const verified = domains.data?.value ?? [];
  const defaultDomain = defaultDomainOf(verified);
  const domainLabel = (name: string) => `@${verified.find((d) => d.name === name)?.unicodeName ?? name}`;

  const submit = async (v: ResourceForm) => {
    try {
      // The drawer may have opened before the domains came, so its initial value can be empty: use the default then.
      const created = await create.mutateAsync({ ...v, domain: domainOrDefault(v.domain, defaultDomain)! });
      guard.done();
      navigate(`/users/${created.id}`);
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t(view === 'rooms' ? 'nav.groups.resources' : 'nav.groups.sharedMailboxes')}
      </Typography.Title>
      <Typography.Paragraph>{t(view === 'rooms' ? 'resources.help' : 'resources.sharedHelp')}</Typography.Paragraph>
      {can(me, 'ResourcesWrite') && (
        <Space className="ba-toolbar ba-commands">
          <GatedButton type="primary" icon={<PlusOutlined />} capability={caps.data?.resourceAccounts} onClick={() => setOpen(true)}>
            {t(view === 'rooms' ? 'resources.add' : 'resources.addShared')}
          </GatedButton>
        </Space>
      )}
      {list.data && !list.data.users.ok && <SourceState result={list.data.users} systemName={t('systems.ID')} onRetry={() => void list.refetch()} />}
      <Loaded query={list}>
      {(!list.data || list.data.users.ok) && (
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
      <Table<UserRow>
        rowKey="id"
        loading={list.isFetching}
        pagination={false}
        dataSource={list.data?.users.value ?? []}
        columns={[
          {
            title: t('users.col.displayName'),
            dataIndex: 'displayName',
            render: (v: string, r) => (
              <Button type="link" className="ba-link-cell" onClick={() => navigate(`/users/${r.id}`)}>
                {v}
              </Button>
            ),
          },
          { title: t('resources.address'), dataIndex: 'userPrincipalName' },
          { title: t('resources.kind'), dataIndex: 'resourceKind', render: (v: string | null) => (v ? <Tag>{t(`resources.kinds.${v}`, { defaultValue: v })}</Tag> : '') },
        ]}
      />
      </div>
      )}
      </Loaded>
      <Space className="ba-pager">
        <Button disabled={cursors.length <= 1} onClick={() => setCursors(cursors.slice(0, -1))}>
          {t('common.previous')}
        </Button>
        <Button disabled={list.isPlaceholderData || !list.data?.nextCursor} onClick={() => setCursors([...cursors, list.data!.nextCursor])}>
          {t('common.next')}
        </Button>
      </Space>
      <Drawer open={open} size={520} title={t(view === 'rooms' ? 'resources.add' : 'resources.addShared')} onClose={guard.close} destroyOnHidden>
        <Form<ResourceForm> form={form} layout="vertical" initialValues={{ kind: view === 'rooms' ? 'ROOM' : 'SHARED_MAILBOX', domain: defaultDomain }} onValuesChange={guard.changed} onFinish={(v) => void submit(v)}>
          <Loaded query={domains} />
          {domains.data && !domains.data.ok && <SourceState result={domains.data} systemName={t('systems.ID')} onRetry={() => void domains.refetch()} />}
          {/* Each page adds its own kind: rooms and equipment here, shared mailboxes on their page (A-025, A-026). */}
          <Form.Item name="kind" label={t('resources.kind')} hidden={view !== 'rooms'}>
            <Select options={(view === 'rooms' ? ['ROOM', 'EQUIPMENT'] : ['SHARED_MAILBOX']).map((k) => ({ value: k, label: t(`resources.kinds.${k}`) }))} />
          </Form.Item>
          <Form.Item name="displayName" label={t('users.field.displayName')} rules={[{ required: true, whitespace: true, message: t('users.required') }]}>
            <Input maxLength={256} />
          </Form.Item>
          <Form.Item label={t('resources.address')} required>
            <Space.Compact block>
              <Form.Item
                name="userNameLocalPart"
                noStyle
                rules={[
                  { required: true, message: t('users.required') },
                  { validator: (_, v?: string) => (!v || validAccountName(v) ? Promise.resolve() : Promise.reject(new Error(t('error.user_name_invalid')))) },
                ]}
              >
                <Input maxLength={64} aria-label={t('resources.address')} />
              </Form.Item>
              <Form.Item name="domain" noStyle rules={[{ validator: (_, v) => (domainOrDefault(v as string | undefined, defaultDomain) ? Promise.resolve() : Promise.reject(new Error(t('users.required')))) }]}>
                <Select aria-label={t('users.field.domain')} className="ba-domain-select" loading={domains.isPending} placeholder={defaultDomain && domainLabel(defaultDomain)} options={verified.map((d) => ({ value: d.name, label: domainLabel(d.name) }))} />
              </Form.Item>
            </Space.Compact>
          </Form.Item>
          <Form.Item noStyle shouldUpdate={(a, b) => a.kind !== b.kind}>
            {({ getFieldValue }) =>
              getFieldValue('kind') === 'ROOM' && (
                <Form.Item name="capacity" label={t('resources.capacity')}>
                  <InputNumber min={1} max={100000} precision={0} />
                </Form.Item>
              )
            }
          </Form.Item>
          <Form.Item name="location" label={t('resources.location')}>
            <Input maxLength={256} />
          </Form.Item>
          <Alert type="info" showIcon className="ba-gap" title={t('resources.permissionsHelp')} />
          <Button type="primary" htmlType="submit" loading={create.isPending || domains.isPending} disabled={domains.isPending}>
            {t(view === 'rooms' ? 'resources.add' : 'resources.addShared')}
          </Button>
        </Form>
      </Drawer>
    </div>
  );
}
