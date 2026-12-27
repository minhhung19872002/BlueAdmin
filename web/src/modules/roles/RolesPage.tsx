import { useState, type ReactNode } from 'react';
import { App, Button, Drawer, Form, List, Input, Modal, Radio, Segmented, Select, Space, Spin, Table, Tag, Typography } from 'antd';
import { CheckOutlined, CloseOutlined, DiffOutlined, UserAddOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { ApiError, signInUrl } from '../../api/client';
import { useRoleAdmin, useRoles, type ProductRole, type Role, type RoleHolder } from '../../api/groups';
import type { Source } from '../../api/users';
import { ExportButton } from '../../components/ExportButton';
import { Loaded } from '../../components/Loaded';
import { SourceState } from '../../components/SourceState';
import { GatedButton, errorText } from '../../components/Gated';
import { useKeptForm } from '../../components/KeptForm';
import { GroupPicker } from '../../components/GroupPicker';
import { UserPicker, type UserOption } from '../../components/UserPicker';
import { ErrorView } from '../../components/Pages';
import { fold } from '../../lib/settingsSearch';
import { Fact, Facts } from '../../components/Facts';
import { FittingTabs } from '../../components/FittingTabs';

/** A role being given, as kept across a fresh sign-in. */
type KeptAssignment = { role?: string; product?: { resourceId: string; code: string }; person: UserOption; group?: boolean };

/** A product role can be held by thousands: the first ones, and more on request. */
function FirstHolders({ holders, tag }: { holders: RoleHolder[]; tag: (h: RoleHolder) => ReactNode }) {
  const { t } = useTranslation();
  const [count, setCount] = useState(50);
  return (
    <Space wrap size={4}>
      {holders.slice(0, count).map(tag)}
      {holders.length > count && (
        <Button size="small" type="link" onClick={() => setCount(count + 200)}>
          {t('roles.moreHolders', { count: holders.length - count })}
        </Button>
      )}
    </Space>
  );
}

/** Admin roles (spec 6.4): BlueID's catalog with what each role allows in BlueAdmin, holders, assignment (contract 1.23, B-10). */
export function RolesPage() {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const roles = useRoles();
  const admin = useRoleAdmin();
  // Giving a role asks for a fresh sign-in: the dialog that was open opens again with what was chosen.
  const draft = useKeptForm<KeptAssignment>('assign-role');
  const [resume, setResume] = useState(draft.kept);
  const [picked, setPicked] = useState<{ role?: string; product?: ProductRole }>();
  const setAssigning = (a: typeof picked) => {
    setResume(undefined);
    setPicked(a);
  };
  const [tab, setTab] = useState<'blueid' | 'products'>(draft.kept?.product ? 'products' : 'blueid');
  // Search and "Compare roles" (up to three) of Role assignments in the Microsoft 365 admin center (docs/11 M-139, M-141).
  const [query, setQuery] = useState('');
  const [comparing, setComparing] = useState<string[]>([]);
  const [showCompare, setShowCompare] = useState(false);
  const [opened, setOpened] = useState<string>();
  const [section, setSection] = useState('general');
  if (roles.isError && !roles.data) return <ErrorView error={roles.error} onRetry={() => void roles.refetch()} />;
  const d = roles.data;
  const canAssign = !!d?.assign.available;
  const keptProduct = resume?.product && d?.productRoles.value?.find((r) => r.resourceId === resume.product?.resourceId && r.code === resume.product.code);
  const resumed = resume && canAssign && (!resume.product || keptProduct) ? { role: d?.roles.find((r) => r.code === resume.role)?.code, product: keptProduct } : undefined;
  const assigning = picked ?? resumed;
  const roleName = (r: Pick<Role, 'code' | 'displayName'>) => t(`roles.name.${r.code}`, { defaultValue: r.displayName ?? r.code });

  const q = fold(query.trim());
  const matches = (...texts: (string | null | undefined)[]) => q === '' || texts.some((x) => x && fold(x).includes(q));
  // Holders count too: a role is found by the sign-in name of who holds it.
  const holderNames = (h: Source<RoleHolder[]>) => (h.value ?? []).map((x) => x.name);
  const shownRoles = (d?.roles ?? []).filter((r) =>
    matches(
      roleName(r),
      r.code,
      t(`roles.description.${r.code}`, { defaultValue: r.description ?? '' }),
      ...holderNames(r.holders),
    ),
  );
  const shownProductRoles = (d?.productRoles.value ?? []).filter((r) =>
    matches(r.displayName, r.code, r.description, r.product ? t(`systems.${r.product}`, { defaultValue: r.product }) : null, ...holderNames(r.holders)),
  );
  const compared = (d?.roles ?? []).filter((r) => comparing.includes(r.code));

  const fail = (e: unknown) => {
    if (e instanceof ApiError && e.code === 'reauth_required') window.location.assign(signInUrl(undefined, true));
    else void message.error(errorText(t, e));
  };

  // A role given for one administrative unit is not the same as the role for everyone.
  const holderText = (h: RoleHolder) =>
    (h.name ?? h.id) + (h.type === 'group' ? ` (${t('roles.groupHolder')})` : '') + (h.via ? ` (${t('roles.via', { group: h.via })})` : '') + (h.scope === 'ORG_UNIT' ? ` (${t('groups.unit')})` : '');
  const holders = (source: Source<RoleHolder[]>, label: string, remove?: (h: RoleHolder) => void) =>
    source.state !== 'Ok' ? (
      <SourceState result={source} systemName={t('systems.ID')} onRetry={() => void roles.refetch()} />
    ) : (source.value ?? []).length === 0 ? (
      <Typography.Text type="secondary" className="ba-words">{t('roles.noHolders')}</Typography.Text>
    ) : (
      <FirstHolders
        // Someone who was searched for is not left behind the others.
        holders={q === '' ? (source.value ?? []) : [...(source.value ?? [])].sort((a, b) => Number(!!b.name && fold(b.name).includes(q)) - Number(!!a.name && fold(a.name).includes(q)))}
        tag={(h) => {
          // What an app holds is set where the app is, and what a group gives at the group: only people and groups can be taken out here.
          const removable = canAssign && !!remove && h.type !== 'application' && !h.via;
          return (
          <Tag
            key={h.assignmentId}
            closable={removable}
            closeIcon={removable ? <CloseOutlined aria-label={t('roles.removeTitle', { role: label, name: h.name ?? h.id })} /> : undefined}
            onClose={(e) => {
              e.preventDefault();
              remove?.(h);
            }}
          >
            {holderText(h)}
          </Tag>
          );
        }}
      />
    );

  const confirmRemove = (label: string, h: RoleHolder, run: () => Promise<void>) =>
    modal.confirm({
      title: t('roles.removeTitle', { role: label, name: h.name ?? h.id }),
      okButtonProps: { danger: true },
      okText: t('groups.removeMember'),
      cancelText: t('home.cancel'),
      onOk: () => run().catch(fail),
    });

  const removeHolder = (r: Role, h: RoleHolder) => confirmRemove(roleName(r), h, () => admin.remove.mutateAsync(h.assignmentId));
  const role = (d?.roles ?? []).find((r) => r.code === opened);

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.roles')}
      </Typography.Title>
      <Typography.Paragraph>{t('roles.help')}</Typography.Paragraph>
      {roles.isPending && <Spin />}
      <Loaded query={roles} />
      {d && (
        <Space orientation="vertical" className="ba-full" size="middle">
          <Typography.Text type="secondary">
            {t('roles.mineLine', { roles: d.myRoles.map((r) => t(`roles.name.${r}`, { defaultValue: r })).join(', ') || t('common.none') })}
          </Typography.Text>
          {/* By where the role comes from, as the admin center splits Entra ID, Exchange, Billing (A-031).
              Segmented, not Tabs: Tabs add an overflow button inside the tablist on a narrow screen (axe). */}
          <Segmented
            className="ba-pivot"
            aria-label={t('roles.sourceLabel')}
            value={tab}
            onChange={(v) => setTab(v as typeof tab)}
            options={(['blueid', 'products'] as const).map((k) => ({ value: k, label: t(`roles.tab.${k}`) }))}
          />
          <div className="ba-command-row">
          <Space wrap size={4} className="ba-toolbar ba-commands">
            <GatedButton type="primary" icon={<UserAddOutlined aria-hidden />} capability={d.assign} onClick={() => setAssigning({})}>
              {t('roles.assign')}
            </GatedButton>
            <ExportButton href="/api/roles/export">
              {t('roles.export')}
            </ExportButton>
            {tab === 'blueid' && (
              <Button icon={<DiffOutlined aria-hidden />} disabled={comparing.length < 2} onClick={() => setShowCompare(true)}>
                {t('roles.compare.button', { count: comparing.length })}
              </Button>
            )}
          </Space>
            <Input.Search
              allowClear
              className="ba-search-inline"
              placeholder={t('roles.search')}
              aria-label={t('roles.search')}
              onChange={(e) => setQuery(e.target.value)}
              onSearch={setQuery}
            />
          </div>
          {[
              {
                key: 'blueid',
                label: t('roles.tab.blueid'),
                children: (
                  <>
                  <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
                  <Table<Role>
                    rowKey="code"
                    loading={roles.isFetching}
                    pagination={false}
                    dataSource={shownRoles}
                    rowSelection={{
                      selectedRowKeys: comparing,
                      hideSelectAll: true,
                      // Roles picked before a search stay picked.
                      preserveSelectedRowKeys: true,
                      onChange: (k) => setComparing((k as string[]).slice(0, 3)),
                      getCheckboxProps: (r: Role) =>
                        ({
                          'aria-label': t('roles.compare.pick', { name: roleName(r) }),
                          disabled: comparing.length >= 3 && !comparing.includes(r.code),
                        }) as Record<string, string | boolean>,
                    }}
                    columns={[
                      { title: t('roles.col.name'), key: 'name', render: (_, r) => (
                        <Button type="link" className="ba-link-cell" onClick={() => { setSection('general'); setOpened(r.code); }}>
                          {roleName(r)}
                        </Button>
                      ) },
                      { title: t('roles.col.description'), key: 'description', render: (_, r) => t(`roles.description.${r.code}`, { defaultValue: r.description ?? '' }) },
                      { title: t('roles.col.privileged'), dataIndex: 'privileged', render: (v: boolean) => (v ? <Tag color="warning">{t('roles.privileged')}</Tag> : '') },
                      {
                        title: t('roles.col.holders'),
                        key: 'holders',
                        render: (_, r) => holders(r.holders, roleName(r), (h) => removeHolder(r, h)),
                      },
                    ]}
                  />
                  </div>
                  </>
                ),
              },
              {
                key: 'products',
                label: t('roles.tab.products'),
                children: (
                  <Space orientation="vertical" className="ba-full">
                  <Typography.Title level={2} className="ba-h3">
                    {t('roles.productRoles')}
                  </Typography.Title>
                  <Typography.Text type="secondary">{t('roles.productRolesHelp')}</Typography.Text>
                  {d.productRoles.state !== 'Ok' && <SourceState result={d.productRoles} systemName={t('systems.ID')} onRetry={() => void roles.refetch()} />}
                  {d.productRoles.state === 'Ok' && (
                    <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
                    <Table<ProductRole>
                      rowKey={(r) => r.resourceId + '/' + r.code}
                      pagination={false}
                      dataSource={shownProductRoles}
                      columns={[
                        { title: t('billing.col.product'), dataIndex: 'product', render: (v: string | null) => (v ? t(`systems.${v}`, { defaultValue: v }) : '') },
                        { title: t('roles.col.name'), key: 'name', render: (_, r) => r.displayName ?? r.code },
                        { title: t('roles.col.description'), dataIndex: 'description' },
                        {
                          title: t('roles.col.holders'),
                          key: 'holders',
                          render: (_, r) =>
                            holders(r.holders, r.displayName ?? r.code, (h) =>
                              confirmRemove(r.displayName ?? r.code, h, () =>
                                admin.product.mutateAsync({ resourceId: r.resourceId, role: r.code, userId: h.type === 'user' ? h.id : undefined, groupId: h.type === 'group' ? h.id : undefined, assign: false }),
                              ),
                            ),
                        },
                        {
                          key: 'actions',
                          render: (_, r) =>
                            canAssign && (
                              <Button size="small" onClick={() => setAssigning({ product: r })}>
                                {t('roles.assignProduct')}
                              </Button>
                            ),
                        },
                      ]}
                    />
                    </div>
                  )}
                  </Space>
                ),
              },
          ].find((section) => section.key === tab)?.children}
          <Modal
            open={showCompare}
            width={880}
            title={t('roles.compare.title')}
            footer={<Button onClick={() => setShowCompare(false)}>{t('common.close')}</Button>}
            onCancel={() => setShowCompare(false)}
          >
            <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('roles.compare.title')}>
              <Table<{ permission: string }>
                size="small"
                rowKey="permission"
                pagination={false}
                dataSource={[...new Set(compared.flatMap((r) => r.permissions))].sort().map((permission) => ({ permission }))}
                columns={[
                  { title: t('roles.compare.permission'), key: 'permission', render: (_, x) => t(`roles.permission.${x.permission}`, { defaultValue: x.permission }) },
                  ...compared.map((r) => ({
                    title: roleName(r),
                    key: r.code,
                    align: 'center' as const,
                    render: (_: unknown, x: { permission: string }) =>
                      r.permissions.includes(x.permission) ? (
                        <CheckOutlined aria-label={t('roles.compare.yes')} />
                      ) : (
                        <Typography.Text type="secondary">{t('roles.compare.no')}</Typography.Text>
                      ),
                  })),
                ]}
              />
            </div>
          </Modal>
          {role && (
            // A role's own panel, as in the Microsoft 365 admin center: General, Assigned, Permissions.
            <Drawer open size={640} title={roleName(role)} onClose={() => setOpened(undefined)}>
              <FittingTabs
                label={t('users.panel.section')}
                activeKey={section}
                onChange={setSection}
                items={[
                  {
                    key: 'general',
                    label: t('groups.general'),
                    children: (
                      <Facts>
                        <Fact wide label={t('roles.col.description')}>{t(`roles.description.${role.code}`, { defaultValue: role.description ?? '' })}</Fact>
                        <Fact label={t('roles.col.privileged')}>{t(role.privileged ? 'common.yes' : 'common.no')}</Fact>
                        <Fact
                          label={t('roles.col.holders')}
                          action={
                            <Button size="small" type="link" onClick={() => setSection('assigned')}>
                              {t('roles.panel.viewAssigned')}
                            </Button>
                          }
                        >
                          {role.holders.state === 'Ok' ? (role.holders.value ?? []).length || t('roles.noHolders') : <SourceState result={role.holders} systemName={t('systems.ID')} onRetry={() => void roles.refetch()} />}
                        </Fact>
                      </Facts>
                    ),
                  },
                  {
                    key: 'assigned',
                    label: t('roles.panel.assigned'),
                    children: (
                      <Space orientation="vertical" className="ba-full" size="middle">
                        <GatedButton type="primary" capability={d.assign} onClick={() => setAssigning({ role: role.code })}>
                          {t('roles.panel.add')}
                        </GatedButton>
                        {role.holders.state !== 'Ok' ? (
                          <SourceState result={role.holders} systemName={t('systems.ID')} onRetry={() => void roles.refetch()} />
                        ) : (
                          <List
                            bordered
                            size="small"
                            pagination={(role.holders.value ?? []).length > 50 ? { pageSize: 50, showSizeChanger: false } : false}
                            dataSource={role.holders.value ?? []}
                            locale={{ emptyText: t('roles.noHolders') }}
                            renderItem={(h) => (
                              <List.Item
                                actions={
                                  canAssign && h.type !== 'application' && !h.via
                                    ? [
                                        <Button
                                          key="r"
                                          size="small"
                                          type="link"
                                          danger
                                          aria-label={`${t('groups.removeMember')} ${h.name ?? h.id}`}
                                          onClick={() => removeHolder(role, h)}
                                        >
                                          {t('groups.removeMember')}
                                        </Button>,
                                      ]
                                    : []
                                }
                              >
                                {holderText(h)}
                              </List.Item>
                            )}
                          />
                        )}
                      </Space>
                    ),
                  },
                  {
                    key: 'permissions',
                    label: t('roles.panel.permissions'),
                    children: (
                      <List
                        bordered
                        size="small"
                        dataSource={role.permissions}
                        locale={{ emptyText: t('common.none') }}
                        renderItem={(p) => <List.Item>{t(`roles.permission.${p}`, { defaultValue: p })}</List.Item>}
                      />
                    ),
                  },
                ]}
              />
            </Drawer>
          )}
          {assigning && (
            <AssignRoleModal
              initialRole={assigning.role}
              roles={d.roles}
              product={assigning.product}
              roleName={roleName}
              onClose={() => setAssigning(undefined)}
              person={picked ? undefined : resume?.person}
              group={!picked && !!resume?.group}
              toGroups={assigning.product ? assigning.product.assignableTo.includes('GROUP') : !!d.assignToGroups?.available}
              notice={picked ? null : draft.notice}
              onAssign={async (role, person, group) => {
                const holder = group ? { groupId: person.value } : { userId: person.value };
                try {
                  if (assigning.product) await admin.product.mutateAsync({ resourceId: assigning.product.resourceId, role: assigning.product.code, ...holder, assign: true });
                  else await admin.assign.mutateAsync({ role, ...holder });
                  void message.success(t('roles.assigned'));
                  setAssigning(undefined);
                } catch (e) {
                  if (e instanceof ApiError && e.code === 'reauth_required') {
                    const p = assigning.product;
                    draft.keep(p ? { product: { resourceId: p.resourceId, code: p.code }, person, group } : { role, person, group });
                  }
                  fail(e);
                }
              }}
            />
          )}
        </Space>
      )}
    </div>
  );
}

function AssignRoleModal({
  initialRole,
  roles,
  product,
  roleName,
  person: kept,
  group: keptGroup,
  toGroups,
  notice,
  onClose,
  onAssign,
}: {
  initialRole?: string;
  roles: Role[];
  product?: ProductRole;
  roleName: (r: Role) => string;
  /** Chosen before a fresh sign-in. */
  person?: UserOption;
  group?: boolean;
  /** The role can go to a group too. */
  toGroups: boolean;
  notice: ReactNode;
  onClose: () => void;
  onAssign: (role: string, person: UserOption, group: boolean) => Promise<void>;
}) {
  const { t } = useTranslation();
  const [role, setRole] = useState(initialRole);
  const [person, setPerson] = useState(kept);
  const [group, setGroup] = useState(!!keptGroup);
  const [busy, setBusy] = useState(false);
  const ready = !!person && (!!product || !!role);
  return (
    <Modal
      open
      title={product ? `${t('roles.assignProduct')}: ${product.displayName ?? product.code}` : t('roles.assignTitle')}
      okText={t('roles.assignProduct')}
      cancelText={t('home.cancel')}
      okButtonProps={{ disabled: !ready }}
      confirmLoading={busy}
      onCancel={onClose}
      onOk={() => {
        setBusy(true);
        void onAssign(product?.code ?? role!, person!, group).finally(() => setBusy(false));
      }}
    >
      {notice}
      <Form layout="vertical">
        {!product && (
          <Form.Item label={t('roles.role')} required>
            <Select aria-label={t('roles.role')} value={role} onChange={setRole} showSearch optionFilterProp="label" options={roles.map((r) => ({ value: r.code, label: roleName(r) }))} />
          </Form.Item>
        )}
        {toGroups && (
          <Form.Item label={t('roles.to')}>
            <Radio.Group
              value={group}
              onChange={(e) => {
                setGroup(e.target.value as boolean);
                setPerson(undefined);
              }}
              options={[{ value: false, label: t('roles.person') }, { value: true, label: t('roles.group') }]}
            />
          </Form.Item>
        )}
        {group ? (
          <Form.Item label={t('roles.group')} required extra={!product && t('roles.groupHelp')}>
            <GroupPicker value={person?.value} name={person?.label} onChange={(id, name) => setPerson(id ? { value: id, label: name ?? id } : undefined)} label={t('roles.group')} without={[]} roleAssignable={!product} />
          </Form.Item>
        ) : (
        <Form.Item label={t('roles.person')} required>
          <UserPicker value={person?.value} labels={person && [person]} onChange={() => undefined} onChangeOptions={(o) => setPerson(o[0])} label={t('roles.person')} />
        </Form.Item>
        )}
      </Form>
    </Modal>
  );
}
