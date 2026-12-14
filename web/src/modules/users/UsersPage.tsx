import { useMemo, useState } from 'react';
import { App, Button, Checkbox, Dropdown, Input, Modal, Popover, Select, Space, Table, Tag, Typography, type TableColumnsType } from 'antd';
import { DownloadOutlined, PlusOutlined, ReloadOutlined, SettingOutlined, UploadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { can, type Me } from '../../api/me';
import { useCapabilities, useDomains, useLicenseOptions, useUserMutations, useUsers, useUserTemplates, type UserRow, type UserTemplate } from '../../api/users';
import { UserTemplatesDrawer } from './UserTemplatesDrawer';
import { BulkResetPasswordDialog } from './BulkResetPasswordDialog';
import { SourceState } from '../../components/SourceState';
import { GatedButton, errorText } from '../../components/Gated';
import { formatDateTime } from '../../lib/format';
import { AddUserWizard } from './AddUserWizard';
import { ImportUsers } from './ImportUsers';
import { UserPanel } from './UserPanel';
import { useRoles } from '../../api/groups';
import { FittingTabs } from '../../components/FittingTabs';
import { OperationProgress } from './OperationProgress';
import { useLabelledSelection } from '../../components/labelledSelection';

const optionalColumns = ['jobTitle', 'department', 'office', 'usageLocation', 'accountType', 'createdAt', 'lastSignInAt'] as const;
type OptionalColumn = (typeof optionalColumns)[number];
const userViews = ['active', 'members', 'guests', 'resources', 'blocked', 'admins', 'licensed', 'unlicensed'];

/** Active users (spec 6.2.1) — views, search, columns, CSV export, cursor paging, bulk actions. */
export function UsersPage({ me, initialView = 'active' }: { me: Me; initialView?: string }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const navigate = useNavigate();
  const { id: openId } = useParams();
  const [view, setView] = useState(initialView);
  const [search, setSearch] = useState('');
  const [domain, setDomain] = useState<string>();
  const [location, setLocation] = useState('');
  // One admin role at a time on the admins view ("Global admins", "Billing admins"… in the Microsoft 365 admin center).
  const [role, setRole] = useState<string>();
  const [orderBy, setOrderBy] = useState('displayName');
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const [selected, setSelected] = useState<string[]>([]);
  const [columns, setColumns] = useState<OptionalColumn[]>(() => {
    const saved = localStorage.getItem('ba-user-columns');
    return saved ? (JSON.parse(saved) as OptionalColumn[]) : ['jobTitle', 'department'];
  });
  const [params] = useSearchParams();
  const [adding, setAdding] = useState(params.get('add') === '1');
  const [importing, setImporting] = useState(false);
  const [template, setTemplate] = useState<UserTemplate>();
  const [managingTemplates, setManagingTemplates] = useState(false);
  const [resettingPasswords, setResettingPasswords] = useState(false);
  const templates = useUserTemplates();
  const [operationId, setOperationId] = useState<string | null>(null);
  const [bulkSku, setBulkSku] = useState<{ action: 'assignLicense' | 'removeLicense' | 'replaceLicense' } | null>(null);
  // "Change domains" (docs/11 M-072): the same user names on another verified domain.
  const [changingDomain, setChangingDomain] = useState(false);
  const [newDomain, setNewDomain] = useState<string>();
  const [sku, setSku] = useState<string>();
  const [fromSku, setFromSku] = useState<string>();

  const cursor = cursors[cursors.length - 1];
  const roleFilter = view === 'admins' ? role : undefined;
  const list = useUsers({ view, search, orderBy, top: 50, cursor, domain, location: location || undefined, role: roleFilter });
  const roles = useRoles(view === 'admins' && can(me, 'RolesRead'));
  const domains = useDomains();
  const caps = useCapabilities();
  const licenseOptions = useLicenseOptions();
  const m = useUserMutations();
  const writable = can(me, 'UsersWrite');

  const resetPaging = () => {
    setCursors([null]);
    setSelected([]);
  };
  const changeView = (v: string) => {
    setView(v);
    resetPaging();
  };

  const cols: TableColumnsType<UserRow> = useMemo(() => {
    const base: TableColumnsType<UserRow> = [
      {
        title: t('users.col.displayName'),
        dataIndex: 'displayName',
        render: (v: string, r) => (
          <Button type="link" className="ba-link-cell" onClick={() => navigate(`/users/${r.id}`)}>
            {v}
          </Button>
        ),
      },
      { title: t('users.col.userPrincipalName'), dataIndex: 'userPrincipalName' },
      {
        title: t('users.col.licenses'),
        dataIndex: 'licenses',
        render: (v: string[]) => (v.length === 0 ? <Typography.Text type="secondary">{t('users.unlicensed')}</Typography.Text> : v.map((s) => <Tag key={s}>{s}</Tag>)),
      },
      {
        title: t('users.col.signIn'),
        dataIndex: 'accountEnabled',
        render: (v: boolean) => (v ? <Tag color="success">{t('users.signInAllowed')}</Tag> : <Tag color="error">{t('users.signInBlocked')}</Tag>),
      },
    ];
    const extra: Record<OptionalColumn, TableColumnsType<UserRow>[number]> = {
      jobTitle: { title: t('users.col.jobTitle'), dataIndex: 'jobTitle' },
      department: { title: t('users.col.department'), dataIndex: 'department' },
      office: { title: t('users.col.office'), dataIndex: 'office' },
      usageLocation: { title: t('users.col.usageLocation'), dataIndex: 'usageLocation' },
      accountType: { title: t('users.col.accountType'), dataIndex: 'accountType', render: (v: string) => t(`users.type.${v}`, { defaultValue: v }) },
      createdAt: { title: t('users.col.createdAt'), dataIndex: 'createdAt', render: (v: string | null) => formatDateTime(v, me.locale, me.timeZone) },
      lastSignInAt: { title: t('users.col.lastSignInAt'), dataIndex: 'lastSignInAt', render: (v: string | null) => formatDateTime(v, me.locale, me.timeZone) },
    };
    return [...base, ...columns.map((c) => extra[c])];
  }, [columns, me.locale, me.timeZone, navigate, t]);

  const runBulk = async (action: string, extraSku?: string, oldSku?: string, toDomain?: string) => {
    try {
      const op = await m.bulk.mutateAsync({ action, userIds: selected, sku: extraSku, fromSku: oldSku, domain: toDomain });
      setOperationId(op.id);
      setSelected([]);
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  const confirmDelete = () =>
    modal.confirm({
      title: t('users.bulk.deleteTitle', { count: selected.length }),
      content: t('users.bulk.deleteBody'),
      okText: t('users.delete'),
      okButtonProps: { danger: true },
      cancelText: t('home.cancel'),
      onOk: () => runBulk('delete'),
    });

  const data = list.data?.users;
  const rows = data?.ok ? (data.value ?? []) : [];
  const selection = useLabelledSelection(rows, (r) => r.id, (r) => r.displayName, selected, setSelected);

  return (
    <div className="ba-page">
      <Space className="ba-page-head" wrap>
        <Typography.Title level={1} className="ba-h1">
          {t(view === 'guests' ? 'nav.users.guests' : 'nav.users.active')}
        </Typography.Title>
      </Space>
      <FittingTabs
        label={t('users.viewLabel')}
        activeKey={view}
        onChange={changeView}
        items={userViews.map((v) => ({ key: v, label: t(`users.view.${v}`) }))}
      />
      <Space wrap className="ba-toolbar">
        {writable && (
          <GatedButton type="primary" icon={<PlusOutlined />} capability={caps.data?.create} onClick={() => setAdding(true)}>
            {t('users.add')}
          </GatedButton>
        )}
        {writable && (
          <Dropdown
            menu={{
              items: [
                ...(templates.list.data ?? []).map((tpl) => ({ key: tpl.id, label: t('users.templates.addFrom', { name: tpl.name }) })),
                ...((templates.list.data ?? []).length > 0 ? [{ type: 'divider' as const }] : []),
                { key: '__manage', label: t('users.templates.manage') },
              ],
              onClick: ({ key }) => {
                if (key === '__manage') setManagingTemplates(true);
                else {
                  setTemplate(templates.list.data?.find((x) => x.id === key));
                  setAdding(true);
                }
              },
            }}
          >
            <Button>{t('users.templates.title')}</Button>
          </Dropdown>
        )}
        {writable && (
          <Button icon={<UploadOutlined />} onClick={() => setImporting(true)}>
            {t('users.import.title')}
          </Button>
        )}
        <Button icon={<DownloadOutlined />} href={`/api/users/export?view=${view}&search=${encodeURIComponent(search)}&domain=${encodeURIComponent(domain ?? '')}&location=${encodeURIComponent(location)}&columns=displayName,userPrincipalName,licenses,accountEnabled,${columns.join(',')}`}>
          {t('users.export')}
        </Button>
        <Button icon={<ReloadOutlined />} onClick={() => void list.refetch()} aria-label={t('users.refresh')} />
        <Popover
          trigger="click"
          title={t('users.columns')}
          content={
            <Checkbox.Group
              className="ba-vertical"
              value={columns}
              onChange={(v) => {
                setColumns(v as OptionalColumn[]);
                localStorage.setItem('ba-user-columns', JSON.stringify(v));
              }}
              options={optionalColumns.map((c) => ({ value: c, label: t(`users.col.${c}`) }))}
            />
          }
        >
          <Button icon={<SettingOutlined />}>{t('users.columns')}</Button>
        </Popover>
        {selected.length > 0 && (
          <Dropdown
            menu={{
              items: [
                { key: 'assignLicense', label: t('users.bulk.assignLicense'), disabled: !can(me, 'LicensesWrite') },
                { key: 'removeLicense', label: t('users.bulk.removeLicense'), disabled: !can(me, 'LicensesWrite') },
                { key: 'replaceLicense', label: t('users.bulk.replaceLicense'), disabled: !can(me, 'LicensesWrite') },
                { key: 'changeDomain', label: t('users.bulk.changeDomain'), disabled: !writable },
                {
                  key: 'block',
                  label: caps.data?.block.awaitingRequest ? `${t('users.block')} — ${t('state.AwaitingBlueId', { request: caps.data.block.awaitingRequest })}` : t('users.block'),
                  disabled: !caps.data?.block.available,
                },
                // Each generated password is shown once, in the answer: up to 20 people in one go (A-008).
                caps.data?.resetPassword.awaitingRequest
                  ? { key: 'resetPassword', label: `${t('users.resetPassword')} — ${t('state.AwaitingBlueId', { request: caps.data.resetPassword.awaitingRequest })}`, disabled: true }
                  : {
                      key: 'resetPassword',
                      label: selected.length > 20 ? `${t('users.resetPassword')} — ${t('users.bulkPw.max')}` : t('users.resetPassword'),
                      disabled: !can(me, 'UsersResetPassword') || selected.length > 20,
                    },
                { type: 'divider' },
                { key: 'delete', label: t('users.delete'), danger: true, disabled: !writable },
              ],
              onClick: ({ key }) => {
                if (key === 'assignLicense' || key === 'removeLicense' || key === 'replaceLicense') setBulkSku({ action: key });
                else if (key === 'changeDomain') setChangingDomain(true);
                else if (key === 'delete') confirmDelete();
                else if (key === 'block') void runBulk('block');
                else if (key === 'resetPassword') setResettingPasswords(true);
              },
            }}
          >
            <Button>{t('users.bulk.actions', { count: selected.length })}</Button>
          </Dropdown>
        )}
        <Input.Search
          allowClear
          className="ba-search-inline"
          placeholder={t('users.search')}
          aria-label={t('users.search')}
          onSearch={(v) => {
            setSearch(v.trim());
            resetPaging();
          }}
        />
        <Select
          allowClear
          className="ba-filter-select"
          aria-label={t('users.filter.domain')}
          placeholder={t('users.filter.domain')}
          value={domain}
          onChange={(v?: string) => {
            setDomain(v);
            resetPaging();
          }}
          options={(domains.data?.ok ? (domains.data.value ?? []) : []).map((d) => ({ value: d.name, label: d.name }))}
        />
        {view === 'admins' && roles.data && (
          <Select
            allowClear
            showSearch
            optionFilterProp="label"
            className="ba-filter-select"
            aria-label={t('users.filter.role')}
            placeholder={t('users.filter.role')}
            value={role}
            onChange={(v?: string) => {
              setRole(v);
              resetPaging();
            }}
            options={roles.data.roles.map((r) => ({ value: r.code, label: t(`roles.name.${r.code}`, { defaultValue: r.displayName ?? r.code }) }))}
          />
        )}
        <Input
          allowClear
          className="ba-filter-code"
          maxLength={2}
          aria-label={t('users.filter.location')}
          placeholder={t('users.filter.location')}
          value={location}
          onChange={(e) => {
            const v = e.target.value.toUpperCase().replace(/[^A-Z]/g, '');
            setLocation(v);
            if (v.length !== 1) resetPaging();
          }}
        />
        <Select
          aria-label={t('users.sort')}
          value={orderBy}
          onChange={(v) => {
            setOrderBy(v);
            resetPaging();
          }}
          options={[
            { value: 'displayName', label: t('users.col.displayName') },
            { value: 'userPrincipalName', label: t('users.col.userPrincipalName') },
          ]}
        />
      </Space>
      {data && !data.ok && <SourceState result={data} systemName={t('systems.ID')} onRetry={() => void list.refetch()} />}
      {list.isError && <SourceState result={{ state: 'Unavailable', system: 'ID' }} systemName={t('systems.ID')} onRetry={() => void list.refetch()} />}
      {/* Scrolls in a wrapper, not with scroll.x: Ant Design would copy "select all" into a hidden measuring row (axe aria-hidden-focus). */}
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
        <Table<UserRow> rowKey="id" size="middle" loading={list.isFetching} columns={cols} dataSource={rows} pagination={false} rowSelection={selection} />
      </div>
      <Space className="ba-pager">
        {list.data?.count != null && <Typography.Text type="secondary">{t('users.total', { count: list.data.count })}</Typography.Text>}
        <Button disabled={cursors.length <= 1} onClick={() => setCursors(cursors.slice(0, -1))}>
          {t('common.previous')}
        </Button>
        <Button disabled={!list.data?.nextCursor} onClick={() => setCursors([...cursors, list.data!.nextCursor])}>
          {t('common.next')}
        </Button>
      </Space>

      <Modal
        open={!!bulkSku}
        title={bulkSku ? t(`users.bulk.${bulkSku.action}`) : ''}
        okText={t('common.apply')}
        cancelText={t('home.cancel')}
        okButtonProps={{ disabled: !sku || (bulkSku?.action === 'replaceLicense' && (!fromSku || fromSku === sku)) }}
        onCancel={() => setBulkSku(null)}
        onOk={() => {
          void runBulk(bulkSku!.action, sku, bulkSku!.action === 'replaceLicense' ? fromSku : undefined);
          setBulkSku(null);
        }}
      >
        {bulkSku?.action === 'replaceLicense' && (
          <>
            <Typography.Paragraph type="secondary">{t('users.bulk.replaceHelp')}</Typography.Paragraph>
            <Typography.Text strong>{t('users.bulk.replaceFrom')}</Typography.Text>
            <Select
              className="ba-full ba-gap"
              aria-label={t('users.bulk.replaceFrom')}
              value={fromSku}
              onChange={setFromSku}
              options={(licenseOptions.data?.options ?? []).map((o) => ({ value: o.sku, label: `${o.productName ?? o.product} — ${o.sku}` }))}
            />
            <Typography.Text strong>{t('users.bulk.replaceTo')}</Typography.Text>
          </>
        )}
        <Select
          className="ba-full"
          aria-label={bulkSku?.action === 'replaceLicense' ? t('users.bulk.replaceTo') : t('users.license')}
          value={sku}
          onChange={setSku}
          options={(licenseOptions.data?.options ?? []).map((o) => ({ value: o.sku, label: `${o.productName ?? o.product} — ${o.sku}` }))}
        />
      </Modal>
      <Modal
        open={changingDomain}
        title={t('users.bulk.changeDomain')}
        okText={t('common.apply')}
        cancelText={t('home.cancel')}
        okButtonProps={{ disabled: !newDomain }}
        onCancel={() => setChangingDomain(false)}
        onOk={() => {
          void runBulk('changeDomain', undefined, undefined, newDomain);
          setChangingDomain(false);
        }}
      >
        <Typography.Paragraph type="secondary">{t('users.bulk.changeDomainHelp', { count: selected.length })}</Typography.Paragraph>
        <Select
          className="ba-full"
          aria-label={t('users.bulk.newDomain')}
          placeholder={t('users.bulk.newDomain')}
          value={newDomain}
          onChange={setNewDomain}
          options={(domains.data?.ok ? (domains.data.value ?? []) : []).filter((d) => d.verified).map((d) => ({ value: d.name, label: d.unicodeName ?? d.name }))}
        />
      </Modal>
      {adding && (
        <AddUserWizard
          template={template}
          onClose={() => {
            setAdding(false);
            setTemplate(undefined);
          }}
          onOpenUser={(id) => navigate(`/users/${id}`)}
        />
      )}
      {resettingPasswords && <BulkResetPasswordDialog userIds={selected} onClose={() => setResettingPasswords(false)} />}
      {managingTemplates && (
        <UserTemplatesDrawer
          writable={writable}
          onClose={() => setManagingTemplates(false)}
          onUse={(tpl) => {
            setManagingTemplates(false);
            setTemplate(tpl);
            setAdding(true);
          }}
        />
      )}
      {importing && <ImportUsers onClose={() => setImporting(false)} />}
      {operationId && <OperationProgress id={operationId} onClose={() => setOperationId(null)} />}
      {openId && <UserPanel me={me} id={openId} onClose={() => navigate('/users')} />}
    </div>
  );
}
