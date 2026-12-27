import { useState } from 'react';
import { DeleteOutlined, KeyOutlined, StopOutlined, UnlockOutlined, UserDeleteOutlined } from '@ant-design/icons';
import { App, Button, Drawer, Form, Input, InputNumber, List, Space, Spin, Switch, Table, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { can, canOnUser, type Me } from '../../api/me';
import { useCapabilities, useLicenseOptions, usePriorityAccounts, useProvisioning, useUser, useUserMutations, type UserDetail } from '../../api/users';
import { ServicePlans } from '../../components/ServicePlans';
import { SourceState } from '../../components/SourceState';
import { ErrorView } from '../../components/Pages';
import { FittingTabs } from '../../components/FittingTabs';
import { Fact, Facts } from '../../components/Facts';
import { GatedButton, errorText } from '../../components/Gated';
import { Loaded } from '../../components/Loaded';
import { signInFailure } from '../../lib/signInFailure';
import { formatDateTime } from '../../lib/format';
import { ProvisioningList } from './ProvisioningList';
import { ProductCardTab } from './ProductCardTab';
import { UserUsageTab } from './UserUsageTab';
import { UserPhoto } from './UserPhoto';
import { OffboardingWizard } from './OffboardingWizard';
import { ResetPasswordDialog } from './ResetPasswordDialog';
import { AddressesDialog } from './AddressesDialog';
import { ContactInfoDrawer, profileFields, profileValue } from './ContactInfoDrawer';
import { RenameDialog } from './RenameDialog';
import { UserGroupsDialog } from './UserGroupsDialog';
import { useKeptForm } from '../../components/KeptForm';
import { UserRolesDialog } from './UserRolesDialog';
import { ApiError, signInUrl } from '../../api/client';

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
    <Drawer open size={760} onClose={onClose} title={d?.user.displayName ?? t(user.isError ? 'error.title' : 'app.loading')} destroyOnHidden>
      {user.isPending && <Spin />}
      {user.isError && <ErrorView error={user.error} onRetry={() => void user.refetch()} />}
      {d && (
        <>
          <div className="ba-person">
            <UserPhoto me={me} user={d.user} />
            <div className="ba-person-about">
            <Space wrap>
            <Typography.Text type="secondary">{d.user.userPrincipalName}</Typography.Text>
            {/* A room or shared mailbox never signs in. */}
            {d.user.accountType === 'RESOURCE' ? null : d.user.accountEnabled ? <Tag color="success">{t('users.signInAllowed')}</Tag> : <Tag color="error">{t('users.signInBlocked')}</Tag>}
            <Tag>{t(`users.type.${d.user.accountType}`, { defaultValue: d.user.accountType })}</Tag>
            {marked && <Tag color="processing">{t('users.priority.tag')}</Tag>}
            {priority.canEdit && (
              <Button size="small" type="link" loading={priority.change.isPending} onClick={() => void togglePriority()}>
                {t(marked ? 'users.priority.remove' : 'users.priority.add')}
              </Button>
            )}
            </Space>
              <UserActions me={me} detail={d} onDeleted={onClose} />
            </div>
          </div>
          <FittingTabs
            label={t('users.panel.section')}
            activeKey={section}
            onChange={setSection}
            items={[
              { key: 'account', label: t('users.panel.account'), children: <AccountTab me={me} detail={d} onRetry={() => void user.refetch()} onSignIns={can(me, 'UsersRead') ? () => setSection('signins') : undefined} /> },
              { key: 'licenses', label: t('users.panel.licenses'), children: <LicensesTab me={me} detail={d} onRetry={() => void user.refetch()} /> },
              ...d.products.map((p) => ({
                key: `product:${p.key}`,
                label: p.name,
                children: <ProductCardTab me={me} userId={d.user.id} product={p.key} name={p.name} adminCenterUrl={p.adminCenterUrl} createdAt={d.user.createdAt} />,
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
                        render: (_, s) => (s.result === 'SUCCESS' ? <Tag color="success">{t('users.signIn.SUCCESS')}</Tag> : <Tag color={s.result === 'INTERRUPTED' ? 'warning' : 'error'}>{signInFailure(t, s.failureCode) || t(`users.signIn.${s.result}`, { defaultValue: s.result })}</Tag>),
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

/** Runs a BlueID action; a stale sign-in for a sensitive one goes through BlueID again (spec 8). */
function useRun() {
  const { t } = useTranslation();
  const { message } = App.useApp();
  return (p: Promise<unknown>, saved = true) =>
    p.then(
      () => {
        if (saved) void message.success(t('common.saved'));
      },
      (e: unknown) => {
        if (e instanceof ApiError && e.code === 'reauth_required') window.location.assign(signInUrl(undefined, true));
        else void message.error(errorText(t, e));
      },
    );
}

/** What can be done to the whole account, above the tabs as in the Microsoft 365 admin center. */
function UserActions({ me, detail, onDeleted }: { me: Me; detail: UserDetail; onDeleted: () => void }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const caps = useCapabilities();
  const m = useUserMutations();
  const run = useRun();
  const [offboarding, setOffboarding] = useState(false);
  const [resetting, setResetting] = useState(false);
  const u = detail.user;
  const writable = canOnUser(me, 'UsersWrite', u);
  const securable = canOnUser(me, 'UsersResetPassword', u);
  const self = u.id === me.sub;
  // Resource accounts never sign in (contract 8.6): no password, sign-in block, sessions or MFA to manage (docs/11 M-123).
  const resource = u.accountType === 'RESOURCE';
  if (!writable && !securable) return null;

  // The Microsoft 365 admin center asks too: a blocked person is locked out of every product at once. Unblocking needs no question.
  const confirmBlock = () =>
    modal.confirm({
      title: t('users.blockTitle', { name: u.displayName }),
      content: t('users.blockBody'),
      okText: t('users.block'),
      okButtonProps: { danger: true },
      cancelText: t('home.cancel'),
      onOk: () => run(m.block.mutateAsync(u.id)),
    });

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

  return (
    <div className="ba-command-row">
      <Space wrap className="ba-commands">
        {!resource && securable && (
          <GatedButton icon={<KeyOutlined />} capability={caps.data?.resetPassword} disabled={self} onClick={() => setResetting(true)}>
            {t('users.resetPassword')}
          </GatedButton>
        )}
        {!resource && writable && (
          <GatedButton
            icon={u.accountEnabled ? <StopOutlined /> : <UnlockOutlined />}
            capability={caps.data?.[u.accountEnabled ? 'block' : 'unblock']}
            disabled={self}
            onClick={() => (u.accountEnabled ? void confirmBlock() : void run(m.unblock.mutateAsync(u.id)))}
          >
            {t(u.accountEnabled ? 'users.block' : 'users.unblock')}
          </GatedButton>
        )}
        {!resource && can(me, 'UsersWrite') && (
          <Button icon={<UserDeleteOutlined />} disabled={self} onClick={() => setOffboarding(true)}>
            {t('offboarding.open')}
          </Button>
        )}
        {writable && (
          <Button danger icon={<DeleteOutlined />} disabled={self} onClick={confirmDelete}>
            {t('users.delete')}
          </Button>
        )}
      </Space>
      {offboarding && <OffboardingWizard me={me} userId={u.id} onClose={() => setOffboarding(false)} />}
      {resetting && <ResetPasswordDialog userId={u.id} name={u.displayName} onClose={() => setResetting(false)} />}
    </div>
  );
}

function AccountTab({ me, detail, onRetry, onSignIns }: { me: Me; detail: UserDetail; onRetry: () => void; onSignIns?: () => void }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const caps = useCapabilities();
  const m = useUserMutations();
  const run = useRun();
  const u = detail.user;
  // Giving a role asks for a fresh sign-in: the dialog opens again with the role that was chosen, for the same person only.
  const roleDraft = useKeptForm<{ userId: string; role: string }>('user-role');
  const mayGiveRoles = detail.roles.ok && can(me, 'RolesWrite') && u.id !== me.sub;
  const [resumed, setResumed] = useState(mayGiveRoles && roleDraft.kept?.userId === u.id);
  const [open, setOpen] = useState<'groups' | 'roles' | 'rename' | 'addresses' | 'contact' | undefined>(resumed ? 'roles' : undefined);
  const close = () => {
    setOpen(undefined);
    setResumed(false);
  };
  const name = u.displayName ?? u.userPrincipalName;
  const writable = canOnUser(me, 'UsersWrite', u);
  const securable = canOnUser(me, 'UsersResetPassword', u);
  // Roles are a tenant-wide matter; a role over some units does not show them (docs/11 M-146).
  const wide = can(me, 'UsersRead');
  const self = u.id === me.sub;
  const signsIn = u.accountType !== 'RESOURCE';
  const contact = profileFields.filter((f) => profileValue(u, f) !== '');
  const link = { size: 'small', type: 'link' } as const;

  return (
    <Space orientation="vertical" className="ba-full" size="large">
      <Facts>
        <Fact
          label={t('users.addresses.label')}
          action={
            writable && (
              <>
                <GatedButton {...link} capability={caps.data?.changeUpn} onClick={() => setOpen('rename')}>
                  {t('users.rename.open')}
                </GatedButton>
                {caps.data?.aliases.available && (
                  <Button {...link} onClick={() => setOpen('addresses')}>
                    {t('users.addresses.open')}
                  </Button>
                )}
              </>
            )
          }
        >
          {(u.addresses ?? []).length === 0 ? u.userPrincipalName : (u.addresses ?? []).map((a) => <div key={a.address}>{a.address}</div>)}
        </Fact>
        {signsIn && (
          <Fact
            label={t('users.col.lastSignInAt')}
            action={
              onSignIns && (
                <Button {...link} onClick={onSignIns}>
                  {t('users.panel.viewSignIns')}
                </Button>
              )
            }
          >
            {u.lastSignInAt ? formatDateTime(u.lastSignInAt, me.locale, me.timeZone) : t('common.none')}
          </Fact>
        )}
        {signsIn && securable && (
          <Fact
            label={t('users.panel.sessions')}
            action={
              <GatedButton
                {...link}
                capability={caps.data?.revokeSessions}
                disabled={self}
                onClick={() => void run(m.revokeSessions.mutateAsync(u.id).then((r) => void message.success(t('users.sessionsRevoked', { count: r.sessions }))), false)}
              >
                {t('users.revokeSessions')}
              </GatedButton>
            }
          >
            {t('users.panel.sessionsHelp')}
          </Fact>
        )}
        {signsIn && securable && (
          <Fact
            label={t('users.panel.mfa')}
            action={
              <GatedButton
                {...link}
                capability={caps.data?.resetMfa}
                disabled={self}
                onClick={() =>
                  modal.confirm({
                    title: t('users.resetMfaTitle', { name: u.displayName }),
                    content: t('users.resetMfaBody'),
                    okText: t('users.resetMfa'),
                    cancelText: t('home.cancel'),
                    onOk: () => run(m.resetMfa.mutateAsync(u.id)),
                  })
                }
              >
                {t('users.resetMfa')}
              </GatedButton>
            }
          >
            {t('users.panel.mfaHelp')}
          </Fact>
        )}
        <Fact
          label={t('users.panel.groups')}
          action={
            detail.groups.ok &&
            can(me, 'GroupsWrite') && (
              <Button {...link} onClick={() => setOpen('groups')}>
                {t('users.panel.manageGroups')}
              </Button>
            )
          }
        >
          {detail.groups.ok ? (
            (detail.groups.value ?? []).map((g) => g.displayName).join(', ') || t('common.none')
          ) : (
            <SourceState result={detail.groups} systemName={t('systems.ID')} onRetry={onRetry} />
          )}
        </Fact>
        {wide && (
          <Fact
            label={t('users.panel.roles')}
            action={
              mayGiveRoles && (
                <Button {...link} onClick={() => setOpen('roles')}>
                  {t('users.panel.manageRoles')}
                </Button>
              )
            }
          >
            {detail.roles.ok ? (
              // A role given for one unit only says so: the same role may be held for the whole organization too.
              [...new Set((detail.roles.value ?? []).map((r) => t(`roles.name.${r.role}`, { defaultValue: r.role }) + (r.scope === 'ORG_UNIT' ? ` (${t('groups.unit')})` : '')))].join(', ') || t('users.panel.noRoles')
            ) : (
              <SourceState result={detail.roles} systemName={t('systems.ID')} onRetry={onRetry} />
            )}
          </Fact>
        )}
        <Fact label={t('users.panel.manager')}>
          {detail.manager.ok ? (detail.manager.value?.displayName ?? t('common.none')) : <SourceState result={detail.manager} systemName={t('systems.ID')} onRetry={onRetry} />}
        </Fact>
        <Fact label={t('users.col.createdAt')}>{formatDateTime(u.createdAt, me.locale, me.timeZone)}</Fact>
        {detail.directReports.ok && (detail.directReports.value ?? []).length > 0 && (
          <Fact wide label={t('users.panel.directReports')}>
            {(detail.directReports.value ?? []).map((r) => r.displayName).join(', ')}
          </Fact>
        )}
        <Fact
          wide
          label={t('users.panel.contact')}
          action={
            writable && (
              <Button {...link} onClick={() => setOpen('contact')}>
                {t('users.panel.manageContact')}
              </Button>
            )
          }
        >
          <div className="ba-contact">
            {contact.map((f) => (
              <div key={f}>
                <Typography.Text type="secondary">{t(`users.field.${f}`)}</Typography.Text>
                <div>{profileValue(u, f)}</div>
              </div>
            ))}
          </div>
        </Fact>
      </Facts>
      {u.resource && <ResourceFields userId={u.id} etag={detail.eTag ?? ''} resource={u.resource} writable={writable} />}
      {open === 'rename' && <RenameDialog userId={u.id} name={u.displayName} upn={u.userPrincipalName} onClose={close} />}
      {open === 'addresses' && <AddressesDialog user={u} onClose={close} />}
      {open === 'groups' && <UserGroupsDialog userId={u.id} userName={name} groups={detail.groups.value ?? []} onClose={close} />}
      {open === 'roles' && (
        <UserRolesDialog
          userId={u.id}
          userName={name}
          held={detail.roles.value ?? []}
          kept={resumed ? roleDraft.kept?.role : undefined}
          notice={resumed && roleDraft.notice}
          onLeave={(role) => roleDraft.keep({ userId: u.id, role })}
          onClose={close}
        />
      )}
      {open === 'contact' && <ContactInfoDrawer user={u} etag={detail.eTag ?? ''} onClose={close} />}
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
  // Without the person's licenses every switch would look off, and could be turned "on" again.
  const writable = detail.licenses.ok && can(me, 'LicensesWrite') && detail.user.accountType !== 'RESOURCE';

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
      {options.data && !options.data.seats.ok && <SourceState result={options.data.seats} systemName={t('systems.ID')} onRetry={() => void options.refetch()} />}
      <Loaded query={options}>
      <List
        bordered
        loading={options.isPending}
        dataSource={options.data?.options ?? []}
        renderItem={(o) => {
          const license = (detail.licenses.value ?? []).find((l) => l.sku === o.sku);
          const via = license?.assignedVia ?? [];
          const direct = via.includes('direct');
          // Without a direct assignment the apps come from the groups: shown as they are, changed on the group.
          const off = direct ? (license?.disabledPlans ?? []) : (license?.plans ?? []).filter((p) => !p.enabled).map((p) => p.id);
          const onByGroup = direct ? (license?.plans ?? []).filter((p) => p.enabled && off.includes(p.id)) : [];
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
              <List.Item.Meta
                title={o.productName ?? o.product}
                description={
                  <>
                    {o.sku}
                    <ServicePlans
                      name={o.productName ?? o.product}
                      plans={license?.plans}
                      off={off}
                      disabled={!writable || !direct || m.licensePlans.isPending}
                      onChange={(disabledPlans) =>
                        void m.licensePlans.mutateAsync({ id: detail.user.id, sku: o.sku, disabledPlans }).catch((e: unknown) => void message.error(errorText(t, e)))
                      }
                    />
                    {onByGroup.length > 0 && <Typography.Text type="secondary">{t('billing.apps.onByGroup', { names: onByGroup.map((p) => p.name).join(', ') })}</Typography.Text>}
                  </>
                }
              />
              {via.some((v) => v !== 'direct') && <Tag>{t('users.panel.viaGroup')}</Tag>}
            </List.Item>
          );
        }}
      />
      </Loaded>
      {can(me, 'UsersRead') && (
        <>
          <Typography.Title level={3} className="ba-h3">
            {t('users.provisioning.title')}
          </Typography.Title>
          <Loaded query={provisioning}>
            <ProvisioningList data={provisioning.data} loading={provisioning.isLoading} />
          </Loaded>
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
    if (Object.keys(changes).length === 0) return void message.info(t('error.no_changes'));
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
          <Form.Item
            name="capacity"
            label={t('resources.capacity')}
            rules={resource.capacity == null ? [] : [{ required: true, message: t('resources.capacityKept', { now: resource.capacity }) }]}
          >
            <InputNumber min={1} max={100000} precision={0} />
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
