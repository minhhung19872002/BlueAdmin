import { useState } from 'react';
import { Alert, App, Button, Form, Input, Modal, Segmented, Select, Space, Table, Tag, Typography } from 'antd';
import { CheckOutlined, CloseOutlined, DownloadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { ApiError, signInUrl } from '../../api/client';
import { useRoleAdmin, useRoles, type ProductRole, type Role, type RoleHolder } from '../../api/groups';
import type { Source } from '../../api/users';
import { SourceState } from '../../components/SourceState';
import { GatedButton, errorText } from '../../components/Gated';
import { UserPicker } from '../../components/UserPicker';
import { ErrorView } from '../../components/Pages';

/** Admin roles (spec 6.4): BlueID's catalog with what each role allows in BlueAdmin, holders, assignment (contract 1.23, B-10). */
export function RolesPage() {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const roles = useRoles();
  const admin = useRoleAdmin();
  const [assigning, setAssigning] = useState<{ role?: string; product?: ProductRole }>();
  const [tab, setTab] = useState<'blueid' | 'products'>('blueid');
  // Search and "Compare roles" (up to three) of Role assignments in the Microsoft 365 admin center (docs/11 M-139, M-141).
  const [query, setQuery] = useState('');
  const [comparing, setComparing] = useState<string[]>([]);
  const [showCompare, setShowCompare] = useState(false);
  if (roles.isError) return <ErrorView error={roles.error} onRetry={() => void roles.refetch()} />;
  const d = roles.data;
  const canAssign = !!d?.assign.available;
  const roleName = (r: Pick<Role, 'code' | 'displayName'>) => t(`roles.name.${r.code}`, { defaultValue: r.displayName ?? r.code });

  const q = query.trim().toLocaleLowerCase();
  const matches = (...texts: (string | null | undefined)[]) => q === '' || texts.some((x) => x?.toLocaleLowerCase().includes(q));
  // Holders count too: a role is found by the sign-in name of who holds it.
  const holderNames = (h: Source<RoleHolder[]>) => (h.value ?? []).map((x) => x.name);
  const shownRoles = (d?.roles ?? []).filter((r) =>
    matches(
      roleName(r),
      r.code,
      t(`roles.description.${r.code}`, { defaultValue: r.description ?? '' }),
      ...holderNames(r.holders),
      // Global administrators are listed apart, above the table.
      ...(r.code === 'GLOBAL_ADMIN' && d ? holderNames(d.globalAdmins) : []),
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

  const holders = (source: Source<RoleHolder[]>, label: string, remove?: (h: RoleHolder) => void) =>
    source.state !== 'Ok' ? (
      <SourceState result={source} systemName={t('systems.ID')} onRetry={() => void roles.refetch()} />
    ) : (source.value ?? []).length === 0 ? (
      <Typography.Text type="secondary">{t('roles.noHolders')}</Typography.Text>
    ) : (
      <Space wrap size={4}>
        {(source.value ?? []).map((h) => (
          <Tag
            key={h.assignmentId}
            closable={canAssign && !!remove}
            closeIcon={canAssign && remove ? <CloseOutlined aria-label={t('roles.removeTitle', { role: label, name: h.name ?? h.id })} /> : undefined}
            onClose={(e) => {
              e.preventDefault();
              remove?.(h);
            }}
          >
            {h.name ?? h.id}
            {h.type === 'group' ? ` (${t('roles.groupHolder')})` : ''}
          </Tag>
        ))}
      </Space>
    );

  const confirmRemove = (label: string, h: RoleHolder, run: () => Promise<void>) =>
    modal.confirm({
      title: t('roles.removeTitle', { role: label, name: h.name ?? h.id }),
      okButtonProps: { danger: true },
      okText: t('groups.removeMember'),
      cancelText: t('home.cancel'),
      onOk: () => run().catch(fail),
    });

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.roles')}
      </Typography.Title>
      <Typography.Paragraph>{t('roles.help')}</Typography.Paragraph>
      {d && (
        <Space orientation="vertical" className="ba-full" size="middle">
          <Alert
            type="info"
            showIcon
            title={t('roles.mine')}
            description={d.myRoles.length === 0 ? t('common.none') : d.myRoles.map((r) => <Tag key={r}>{t(`roles.name.${r}`, { defaultValue: r })}</Tag>)}
          />
          <Typography.Title level={2} className="ba-h3">
            {t('roles.globalAdmins')}
          </Typography.Title>
          {holders(d.globalAdmins, t('roles.name.GLOBAL_ADMIN'))}
          <div className="ba-command-row">
          <Space wrap size={4} className="ba-toolbar ba-commands">
            <GatedButton type="primary" capability={d.assign} onClick={() => setAssigning({})}>
              {t('roles.assign')}
            </GatedButton>
            <Button icon={<DownloadOutlined />} href="/api/roles/export">
              {t('roles.export')}
            </Button>
            {tab === 'blueid' && (
              <Button disabled={comparing.length < 2} onClick={() => setShowCompare(true)}>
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
          {/* By where the role comes from, as the admin center splits Entra ID, Exchange, Billing (A-031).
              Segmented, not Tabs: Tabs add an overflow button inside the tablist on a narrow screen (axe). */}
          <Segmented
            className="ba-gap ba-pivot"
            aria-label={t('roles.sourceLabel')}
            value={tab}
            onChange={(v) => setTab(v as typeof tab)}
            options={(['blueid', 'products'] as const).map((k) => ({ value: k, label: t(`roles.tab.${k}`) }))}
          />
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
                      onChange: (k) => setComparing((k as string[]).slice(0, 3)),
                      getCheckboxProps: (r: Role) =>
                        ({
                          'aria-label': t('roles.compare.pick', { name: roleName(r) }),
                          disabled: comparing.length >= 3 && !comparing.includes(r.code),
                        }) as Record<string, string | boolean>,
                    }}
                    expandable={{
                      expandedRowRender: (r) => (
                        <Space wrap>
                          {r.permissions.map((p) => (
                            <Tag key={p}>{t(`roles.permission.${p}`, { defaultValue: p })}</Tag>
                          ))}
                        </Space>
                      ),
                    }}
                    columns={[
                      { title: t('roles.col.name'), key: 'name', render: (_, r) => roleName(r) },
                      { title: t('roles.col.description'), key: 'description', render: (_, r) => t(`roles.description.${r.code}`, { defaultValue: r.description ?? '' }) },
                      { title: t('roles.col.privileged'), dataIndex: 'privileged', render: (v: boolean) => (v ? <Tag color="warning">{t('roles.privileged')}</Tag> : '') },
                      {
                        title: t('roles.col.holders'),
                        key: 'holders',
                        render: (_, r) => holders(r.holders, roleName(r), (h) => confirmRemove(roleName(r), h, () => admin.remove.mutateAsync(h.assignmentId))),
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
          {assigning && (
            <AssignRoleModal
              roles={d.roles}
              product={assigning.product}
              roleName={roleName}
              onClose={() => setAssigning(undefined)}
              onAssign={async (role, userId) => {
                try {
                  if (assigning.product) await admin.product.mutateAsync({ resourceId: assigning.product.resourceId, role: assigning.product.code, userId, assign: true });
                  else await admin.assign.mutateAsync({ role, userId });
                  void message.success(t('roles.assigned'));
                  setAssigning(undefined);
                } catch (e) {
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
  roles,
  product,
  roleName,
  onClose,
  onAssign,
}: {
  roles: Role[];
  product?: ProductRole;
  roleName: (r: Role) => string;
  onClose: () => void;
  onAssign: (role: string, userId: string) => Promise<void>;
}) {
  const { t } = useTranslation();
  const [role, setRole] = useState<string>();
  const [userId, setUserId] = useState<string>();
  const [busy, setBusy] = useState(false);
  const ready = !!userId && (!!product || !!role);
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
        void onAssign(product?.code ?? role!, userId!).finally(() => setBusy(false));
      }}
    >
      <Form layout="vertical">
        {!product && (
          <Form.Item label={t('roles.role')} required>
            <Select aria-label={t('roles.role')} value={role} onChange={setRole} showSearch optionFilterProp="label" options={roles.map((r) => ({ value: r.code, label: roleName(r) }))} />
          </Form.Item>
        )}
        <Form.Item label={t('roles.person')} required>
          <UserPicker value={userId} onChange={setUserId} label={t('roles.person')} />
        </Form.Item>
      </Form>
    </Modal>
  );
}
