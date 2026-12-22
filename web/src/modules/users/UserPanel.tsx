import { useEffect, useState } from 'react';
import { App, Button, Descriptions, Drawer, Form, Input, InputNumber, List, Space, Spin, Switch, Table, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { can, canOnUser, type Me } from '../../api/me';
import { useCapabilities, useLicenseOptions, usePriorityAccounts, useProvisioning, useUser, useUserMutations, type UserDetail } from '../../api/users';
import { SourceState } from '../../components/SourceState';
import { ErrorView } from '../../components/Pages';
import { FittingTabs } from '../../components/FittingTabs';
import { GatedButton, errorText } from '../../components/Gated';
import { formatDateTime } from '../../lib/format';
import { ProvisioningList } from './ProvisioningList';
import { ProductCardTab } from './ProductCardTab';
import { UserUsageTab } from './UserUsageTab';
import { UserPhoto } from './UserPhoto';
import { OffboardingWizard } from './OffboardingWizard';
import { ResetPasswordDialog } from './ResetPasswordDialog';
import { AddressesDialog } from './AddressesDialog';
import { RenameDialog } from './RenameDialog';
import { UserGroupsDialog } from './UserGroupsDialog';
import { UserRolesDialog } from './UserRolesDialog';
import { ApiError, signInUrl } from '../../api/client';

const profileFields = [
  'displayName', 'givenName', 'familyName', 'jobTitle', 'department', 'office', 'mobilePhone', 'businessPhone', 'employeeId', 'usageLocation',
  // BlueID 1.30 (B-24): saved only while the organization turns them on (Settings › Security & privacy).
  'pronouns', 'namePronunciation',
] as const;
const maxLength: Partial<Record<(typeof profileFields)[number], number>> = { usageLocation: 2, pronouns: 40, namePronunciation: 100 };
type ProfileField = (typeof profileFields)[number];

/** One user (spec 6.2.4): account, licenses and apps, a tab per product, recent sign-ins. */
export function UserPanel({ me, id, onClose }: { me: Me; id: string; onClose: () => void }) {
  const { t } = useTranslation();
  const user = useUser(id);
  const d = user.data;
  const [section, setSection] = useState('account');
  const { message } = App.useApp();
  const priority = usePriorityAccounts(can(me, 'UsersRead'));
  const marked = priority.ids.has(id);
  const togglePriority = () =>
    priority.change.mutateAsync({ userIds: [id], add: !marked }).then(
      () => void message.success(t(marked ? 'users.priority.removed' : 'users.priority.added', { count: 1 })),
      (e: unknown) => void message.error(errorText(t, e)),
    );
  return (
    <Drawer open size={760} onClose={onClose} title={d?.user.displayName ?? t('app.loading')} destroyOnHidden>
      {user.isPending && <Spin />}
      {user.isError && <ErrorView error={user.error} onRetry={() => void user.refetch()} />}
      {d && (
        <>
          <Space wrap className="ba-gap">
            <UserPhoto me={me} user={d.user} />
            <Typography.Text type="secondary">{d.user.userPrincipalName}</Typography.Text>
            {d.user.accountEnabled ? <Tag color="success">{t('users.signInAllowed')}</Tag> : <Tag color="error">{t('users.signInBlocked')}</Tag>}
            <Tag>{t(`users.type.${d.user.accountType}`, { defaultValue: d.user.accountType })}</Tag>
            {marked && <Tag color="processing">{t('users.priority.tag')}</Tag>}
            {priority.canEdit && (
              <Button size="small" type="link" loading={priority.change.isPending} onClick={() => void togglePriority()}>
                {t(marked ? 'users.priority.remove' : 'users.priority.add')}
              </Button>
            )}
          </Space>
          <FittingTabs
            label={t('users.panel.section')}
            activeKey={section}
            onChange={setSection}
            items={[
              { key: 'account', label: t('users.panel.account'), children: <AccountTab me={me} detail={d} onDeleted={onClose} onRetry={() => void user.refetch()} /> },
              { key: 'licenses', label: t('users.panel.licenses'), children: <LicensesTab me={me} detail={d} onRetry={() => void user.refetch()} /> },
              ...d.products.map((p) => ({
                key: `product:${p.key}`,
                label: p.name,
                children: <ProductCardTab me={me} userId={d.user.id} product={p.key} name={p.name} adminCenterUrl={p.adminCenterUrl} />,
              })),
              ...(can(me, 'ReportsRead') ? [{ key: 'usage', label: t('users.panel.usage'), children: <UserUsageTab me={me} userId={d.user.id} /> }] : []),
              ...(can(me, 'UsersRead') ? [{
                key: 'signins',
                label: t('users.panel.signIns'),
                children: d.signIns.ok ? (
                  <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
                  <Table
                    size="small"
                    rowKey="id"
                    pagination={false}
                    dataSource={d.signIns.value ?? []}
                    locale={{ emptyText: t('common.none') }}
                    columns={[
                      { title: t('reports.identity.col.occurredAt'), dataIndex: 'occurredAt', render: (v: string) => formatDateTime(v, me.locale, me.timeZone) },
                      { title: t('reports.identity.col.application'), key: 'app', render: (_, s) => s.application ?? s.clientId },
                      {
                        title: t('reports.identity.col.result'),
                        key: 'result',
                        render: (_, s) => (s.result === 'SUCCESS' ? <Tag color="success">{t('users.signIn.SUCCESS')}</Tag> : <Tag color="error">{s.failureCode ?? s.result}</Tag>),
                      },
                      { title: t('reports.identity.col.ip'), dataIndex: 'ip' },
                    ]}
                  />
                  </div>
                ) : (
                  <SourceState result={d.signIns} systemName={t('systems.ID')} onRetry={() => void user.refetch()} />
                ),
              }] : []),
            ]}
          />
        </>
      )}
    </Drawer>
  );
}

function AccountTab({ me, detail, onDeleted, onRetry }: { me: Me; detail: UserDetail; onDeleted: () => void; onRetry: () => void }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const caps = useCapabilities();
  const m = useUserMutations();
  const [form] = Form.useForm<Record<ProfileField, string>>();
  const u = detail.user;
  const writable = canOnUser(me, 'UsersWrite', u);
  const securable = canOnUser(me, 'UsersResetPassword', u);
  // Roles are a tenant-wide matter; a role over some units does not show them (docs/11 M-146).
  const wide = can(me, 'UsersRead');
  const groupsWritable = can(me, 'GroupsWrite');
  const [managingGroups, setManagingGroups] = useState(false);
  const rolesWritable = can(me, 'RolesWrite');
  const [managingRoles, setManagingRoles] = useState(false);
  const self = u.id === me.sub;
  // Resource accounts never sign in (contract 8.6): no password, sign-in block, sessions or MFA to manage (docs/11 M-123).
  const resource = u.accountType === 'RESOURCE';
  const [offboarding, setOffboarding] = useState(false);
  const [resetting, setResetting] = useState(false);
  const [renaming, setRenaming] = useState(false);
  const [managingAddresses, setManagingAddresses] = useState(false);

  useEffect(() => {
    form.setFieldsValue(Object.fromEntries(profileFields.map((f) => [f, (u[f] as string | null) ?? ''])) as Record<ProfileField, string>);
  }, [form, u]);

  const save = async (values: Record<ProfileField, string>) => {
    const changes = Object.fromEntries(
      profileFields.filter((f) => (values[f] ?? '') !== ((u[f] as string | null) ?? '')).map((f) => [f, values[f] === '' ? null : values[f]]),
    );
    if (Object.keys(changes).length === 0) return;
    try {
      await m.update.mutateAsync({ id: u.id, etag: detail.eTag ?? '', changes });
      void message.success(t('common.saved'));
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  const confirmDelete = () =>
    modal.confirm({
      title: t('users.deleteTitle', { name: u.displayName }),
      content: t('users.deleteBody'),
      okText: t('users.delete'),
      okButtonProps: { danger: true },
      cancelText: t('home.cancel'),
      onOk: async () => {
        try {
          await m.remove.mutateAsync(u.id);
          onDeleted();
        } catch (e) {
          void message.error(errorText(t, e));
        }
      },
    });

  /** Runs a BlueID action; a stale sign-in for a sensitive one goes through BlueID again (spec 8). */
  const run = (p: Promise<unknown>, saved = true) =>
    p.then(
      () => {
        if (saved) void message.success(t('common.saved'));
      },
      (e: unknown) => {
        if (e instanceof ApiError && e.code === 'reauth_required') window.location.assign(signInUrl(undefined, true));
        else void message.error(errorText(t, e));
      },
    );

  const action = (key: 'resetPassword' | 'block' | 'unblock' | 'revokeSessions' | 'resetMfa', onClick?: () => void) => (
    <GatedButton key={key} capability={caps.data?.[key]} disabled={self} onClick={onClick}>
      {t(`users.${key}`)}
    </GatedButton>
  );

  return (
    <Space orientation="vertical" className="ba-full" size="large">
      {(writable || securable) && (
        <Space wrap>
          {!resource && securable && action('resetPassword', () => setResetting(true))}
          {writable && (
            <GatedButton capability={caps.data?.changeUpn} onClick={() => setRenaming(true)}>
              {t('users.rename.open')}
            </GatedButton>
          )}
          {!resource && writable && (u.accountEnabled ? action('block', () => run(m.block.mutateAsync(u.id))) : action('unblock', () => run(m.unblock.mutateAsync(u.id))))}
          {!resource && securable && action('revokeSessions', () =>
            run(m.revokeSessions.mutateAsync(u.id).then((r) => void message.success(t('users.sessionsRevoked', { count: r.sessions }))), false),
          )}
          {!resource && securable && action('resetMfa', () =>
            modal.confirm({
              title: t('users.resetMfaTitle', { name: u.displayName }),
              content: t('users.resetMfaBody'),
              okText: t('users.resetMfa'),
              cancelText: t('home.cancel'),
              onOk: () => run(m.resetMfa.mutateAsync(u.id)),
            }),
          )}
          {u.accountType !== 'RESOURCE' && can(me, 'UsersWrite') && (
            <Button disabled={self} onClick={() => setOffboarding(true)}>
              {t('offboarding.open')}
            </Button>
          )}
          {writable && (
            <Button danger disabled={self} onClick={confirmDelete}>
              {t('users.delete')}
            </Button>
          )}
        </Space>
      )}
      {offboarding && <OffboardingWizard me={me} userId={u.id} onClose={() => setOffboarding(false)} />}
      {resetting && <ResetPasswordDialog userId={u.id} name={u.displayName} onClose={() => setResetting(false)} />}
      {renaming && <RenameDialog userId={u.id} name={u.displayName} upn={u.userPrincipalName} onClose={() => setRenaming(false)} />}
      <Form form={form} layout="vertical" disabled={!writable} onFinish={(v) => void save(v)}>
        <div className="ba-form-grid">
          {profileFields.map((f) => (
            <Form.Item key={f} name={f} label={t(`users.field.${f}`)} rules={f === 'displayName' ? [{ required: true, message: t('users.required') }] : []}>
              <Input maxLength={maxLength[f] ?? 256} />
            </Form.Item>
          ))}
        </div>
        {writable && (
          <Button type="primary" htmlType="submit" loading={m.update.isPending}>
            {t('home.save')}
          </Button>
        )}
      </Form>
      {resource && u.resource && <ResourceFields userId={u.id} etag={detail.eTag ?? ''} resource={u.resource} writable={writable} />}
      <Descriptions column={1} size="small" bordered>
        <Descriptions.Item label={t('users.addresses.label')}>
          {(u.addresses ?? []).map((a) => (
            <Tag key={a.address}>{a.address}</Tag>
          ))}
          {writable && caps.data?.aliases.available && (
            <Button size="small" type="link" onClick={() => setManagingAddresses(true)}>
              {t('users.addresses.open')}
            </Button>
          )}
          {managingAddresses && <AddressesDialog user={u} onClose={() => setManagingAddresses(false)} />}
        </Descriptions.Item>
        <Descriptions.Item label={t('users.panel.manager')}>
          {detail.manager.ok ? (detail.manager.value?.displayName ?? t('common.none')) : <SourceState result={detail.manager} systemName={t('systems.ID')} onRetry={onRetry} />}
        </Descriptions.Item>
        <Descriptions.Item label={t('users.panel.groups')}>
          {detail.groups.ok ? (
            <>
              {(detail.groups.value ?? []).length === 0 ? t('common.none') : (detail.groups.value ?? []).map((g) => <Tag key={g.id}>{g.displayName}</Tag>)}
              {groupsWritable && (
                <Button size="small" type="link" onClick={() => setManagingGroups(true)}>
                  {t('users.panel.manageGroups')}
                </Button>
              )}
              {managingGroups && <UserGroupsDialog userId={u.id} userName={u.displayName ?? u.userPrincipalName} groups={detail.groups.value ?? []} onClose={() => setManagingGroups(false)} />}
            </>
          ) : (
            <SourceState result={detail.groups} systemName={t('systems.ID')} onRetry={onRetry} />
          )}
        </Descriptions.Item>
        {wide && (
          <Descriptions.Item label={t('users.panel.roles')}>
            {detail.roles.ok ? (
              <>
                {(detail.roles.value ?? []).length === 0 ? t('common.none') : (detail.roles.value ?? []).map((r) => <Tag key={r.id}>{t(`roles.name.${r.role}`, { defaultValue: r.role })}</Tag>)}
                {rolesWritable && !self && (
                  <Button size="small" type="link" onClick={() => setManagingRoles(true)}>
                    {t('users.panel.manageRoles')}
                  </Button>
                )}
                {managingRoles && <UserRolesDialog userId={u.id} userName={u.displayName ?? u.userPrincipalName} held={detail.roles.value ?? []} onClose={() => setManagingRoles(false)} />}
              </>
            ) : (
              <SourceState result={detail.roles} systemName={t('systems.ID')} onRetry={onRetry} />
            )}
          </Descriptions.Item>
        )}
        <Descriptions.Item label={t('users.col.createdAt')}>{formatDateTime(u.createdAt, me.locale, me.timeZone)}</Descriptions.Item>
        <Descriptions.Item label={t('users.col.lastSignInAt')}>{formatDateTime(u.lastSignInAt, me.locale, me.timeZone)}</Descriptions.Item>
      </Descriptions>
      {detail.directReports.ok && (detail.directReports.value ?? []).length > 0 && (
        <List
          header={t('users.panel.directReports')}
          size="small"
          bordered
          dataSource={detail.directReports.value ?? []}
          renderItem={(r) => <List.Item>{r.displayName}</List.Item>}
        />
      )}
    </Space>
  );
}

function LicensesTab({ me, detail, onRetry }: { me: Me; detail: UserDetail; onRetry: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const options = useLicenseOptions();
  const provisioning = useProvisioning(can(me, 'UsersRead') ? detail.user.id : null, true);
  const m = useUserMutations();
  const assigned = new Set((detail.licenses.value ?? []).map((l) => l.sku));
  const writable = can(me, 'LicensesWrite') && detail.user.accountType !== 'RESOURCE';

  const toggle = async (sku: string, assign: boolean) => {
    try {
      await m.license.mutateAsync({ id: detail.user.id, sku, assign });
      void provisioning.refetch();
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  return (
    <Space orientation="vertical" className="ba-full" size="large">
      {!detail.licenses.ok && <SourceState result={detail.licenses} systemName={t('systems.ID')} onRetry={onRetry} />}
      {options.data && !options.data.seats.ok && <SourceState result={options.data.seats} systemName={t('systems.ID')} />}
      <List
        bordered
        dataSource={options.data?.options ?? []}
        renderItem={(o) => {
          const via = (detail.licenses.value ?? []).find((l) => l.sku === o.sku)?.assignedVia ?? [];
          return (
            <List.Item
              actions={[
                <Switch
                  key="s"
                  aria-label={`${o.productName ?? o.product} ${o.sku}`}
                  checked={assigned.has(o.sku)}
                  disabled={!writable || (via.length > 0 && !via.includes('direct'))}
                  loading={m.license.isPending && m.license.variables?.sku === o.sku}
                  onChange={(v) => void toggle(o.sku, v)}
                />,
              ]}
            >
              <List.Item.Meta title={o.productName ?? o.product} description={o.sku} />
              {via.some((v) => v !== 'direct') && <Tag>{t('users.panel.viaGroup')}</Tag>}
            </List.Item>
          );
        }}
      />
      {can(me, 'UsersRead') && (
        <>
          <Typography.Title level={3} className="ba-h3">
            {t('users.provisioning.title')}
          </Typography.Title>
          <ProvisioningList data={provisioning.data} loading={provisioning.isLoading} />
        </>
      )}
    </Space>
  );
}

/** A room's size and any resource account's place (contract 8.6, docs/11 M-123); BlueID takes capacity on rooms only, never removes it, and "" removes the place. */
function ResourceFields({ userId, etag, resource, writable }: { userId: string; etag: string; resource: { kind: string; capacity: number | null; location: string | null }; writable: boolean }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const m = useUserMutations();
  const room = resource.kind === 'ROOM';
  const save = async (v: { capacity?: number | null; location?: string }) => {
    const changes: Record<string, string | number | null> = {};
    if (room && v.capacity != null && v.capacity !== resource.capacity) changes.capacity = v.capacity;
    if ((v.location ?? '') !== (resource.location ?? '')) changes.location = v.location ?? '';
    if (Object.keys(changes).length === 0) return;
    try {
      await m.update.mutateAsync({ id: userId, etag, changes });
      void message.success(t('common.saved'));
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };
  return (
    <Form layout="vertical" disabled={!writable} initialValues={{ capacity: resource.capacity, location: resource.location ?? '' }} onFinish={(v) => void save(v)} key={`${etag}`}>
      <Typography.Paragraph strong>{t(`resources.kinds.${resource.kind}`, { defaultValue: resource.kind })}</Typography.Paragraph>
      <div className="ba-form-grid">
        {room && (
          <Form.Item name="capacity" label={t('resources.capacity')}>
            <InputNumber min={1} max={100000} />
          </Form.Item>
        )}
        <Form.Item name="location" label={t('resources.location')}>
          <Input maxLength={256} />
        </Form.Item>
      </div>
      {writable && (
        <Button htmlType="submit" loading={m.update.isPending}>
          {t('resources.saveDetails')}
        </Button>
      )}
    </Form>
  );
}
