import { useMemo, useState } from 'react';
import { Alert, App, Button, Checkbox, Dropdown, Input, Modal, Popover, Select, Space, Table, Tag, Typography, type TableColumnsType } from 'antd';
import { CloseOutlined, EllipsisOutlined, FileTextOutlined, FilterOutlined, KeyOutlined, PlusOutlined, ReloadOutlined, SafetyCertificateOutlined, SettingOutlined, UploadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import { can, canInUnits, type Me } from '../../api/me';
import { useCapabilities, useDomains, useLicenseOptions, usePriorityAccounts, useUserFilters, useUserMutations, useUsers, useUserTemplates, type UserFilter, type UserRow, type UserTemplate } from '../../api/users';
import { UserTemplatesDrawer } from './UserTemplatesDrawer';
import { BulkResetPasswordDialog } from './BulkResetPasswordDialog';
import { ExportButton } from '../../components/ExportButton';
import { SourceState } from '../../components/SourceState';
import { GatedButton, errorText } from '../../components/Gated';
import { ListCut } from '../../components/ListCut';
import { pickerText } from '../../components/Loaded';
import { formatDateTime } from '../../lib/format';
import { savedColumns } from '../../lib/savedColumns';
import { useAddLink } from '../../lib/useAddLink';
import { AddUserWizard } from './AddUserWizard';
import { ImportUsers } from './ImportUsers';
import { UserPanel } from './UserPanel';
import { useRoles } from '../../api/groups';
import { FittingTabs } from '../../components/FittingTabs';
import { OperationProgress } from './OperationProgress';
import { useLabelledSelection } from '../../components/labelledSelection';
import { useKeptForm } from '../../components/KeptForm';
import type { UserOption } from '../../components/UserPicker';

const optionalColumns = ['jobTitle', 'department', 'office', 'usageLocation', 'accountType', 'createdAt', 'lastSignInAt'] as const;
type OptionalColumn = (typeof optionalColumns)[number];
const userSources = ['LOCAL', 'SCIM', 'LDAP_SYNC', 'JIT'];
const userViews = ['active', 'members', 'guests', 'resources', 'blocked', 'admins', 'licensed', 'unlicensed'];
/** Built-in filters, in the Filters menu so the tabs still fit a laptop; the one in use shows as a tab. */
const filterViews = ['priority', 'mailboxUnlicensed', 'licenseErrors'];

type KeptReset = { people: UserOption[]; mustChange: boolean };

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
  // Department, job title and source (synced or not) filters, and saved filters shared by the organization (docs/11 M-055, M-056, M-057).
  const [department, setDepartment] = useState('');
  const [jobTitle, setJobTitle] = useState('');
  const [source, setSource] = useState<string>();
  const [office, setOffice] = useState('');
  const [signIn, setSignIn] = useState<string>();
  const [heldSku, setHeldSku] = useState<string>();
  const [activeFilter, setActiveFilter] = useState<UserFilter>();
  const [filterForm, setFilterForm] = useState<{ id?: string; name: string } | null>(null);
  // Text boxes keep their own typing; a new key shows the values of an applied saved filter.
  const [inputsKey, setInputsKey] = useState(0);
  // Someone with only unit-scoped roles sees the people of their units, not the organization's templates and filters (docs/11 M-146).
  const unitsOnly = !can(me, 'UsersRead');
  const savedFilters = useUserFilters(!unitsOnly);
  const priority = usePriorityAccounts(!unitsOnly);
  const [orderBy, setOrderBy] = useState('displayName');
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const [picked, setSelected] = useState<string[]>([]);
  const [columns, setColumns] = useState<OptionalColumn[]>(() => savedColumns('ba-user-columns', optionalColumns, ['jobTitle', 'department']));
  const [adding, setAdding] = useAddLink();
  const [importing, setImporting] = useState(false);
  const [template, setTemplate] = useState<UserTemplate>();
  const [managingTemplates, setManagingTemplates] = useState(false);
  // Setting passwords asks for a fresh sign-in: the window opens again for the same people, by name.
  const resetDraft = useKeptForm<KeptReset>('bulk-reset');
  const [resetting, setResetting] = useState<Partial<KeptReset> & { people: UserOption[] } | undefined>(resetDraft.kept);
  const templates = useUserTemplates(can(me, 'UsersWrite'));
  const [operationId, setOperationId] = useState<string | null>(null);
  const [bulkSku, setBulkSku] = useState<{ action: 'assignLicense' | 'removeLicense' | 'replaceLicense' } | null>(null);
  // "Change domains" (docs/11 M-072): the same user names on another verified domain.
  const [changingDomain, setChangingDomain] = useState(false);
  const [newDomain, setNewDomain] = useState<string>();
  const [sku, setSku] = useState<string>();
  const [fromSku, setFromSku] = useState<string>();

  const cursor = cursors[cursors.length - 1];
  const roleFilter = view === 'admins' ? role : undefined;
  // A country code has two letters: the first one alone is still being typed.
  const country = location.length === 2 ? location : '';
  const list = useUsers({
    view, search, orderBy, top: 50, cursor, domain, location: country || undefined, role: roleFilter,
    department: department || undefined, jobTitle: jobTitle || undefined, source, office: office || undefined, signIn, sku: heldSku,
  });
  const exportQuery = new URLSearchParams({ view, search, domain: domain ?? '', location: country, department, jobTitle, source: source ?? '', office, signIn: signIn ?? '', ...(heldSku ? { sku: heldSku } : {}), ...(roleFilter ? { role: roleFilter } : {}) }).toString();
  // Someone picked who has left the list since (deleted from their panel, say) is no longer counted or acted on.
  const seen = list.data?.users.ok ? new Set((list.data.users.value ?? []).map((u) => u.id)) : undefined;
  const selected = seen ? picked.filter((id) => seen.has(id)) : picked;
  const moreFilters = [office, signIn, heldSku].filter(Boolean).length;

  const applyFilter = (f?: UserFilter) => {
    setActiveFilter(f);
    setView(f?.view ?? view);
    setSearch(f?.search ?? '');
    setDomain(f?.domain ?? undefined);
    setLocation(f?.location ?? '');
    setDepartment(f?.department ?? '');
    setJobTitle(f?.jobTitle ?? '');
    setSource(f?.source ?? undefined);
    setOffice(f?.office ?? '');
    setSignIn(f?.signIn ?? undefined);
    setHeldSku(f?.sku ?? undefined);
    setRole(f?.role ?? undefined);
    setInputsKey((k) => k + 1);
    resetPaging();
  };

  const saveFilter = async () => {
    if (!filterForm?.name.trim()) return;
    const body = {
      name: filterForm.name.trim(), view, search: search || null, domain: domain ?? null, location: country || null,
      department: department || null, jobTitle: jobTitle || null, source: source ?? null, role: roleFilter ?? null,
      office: office || null, signIn: signIn ?? null, sku: heldSku ?? null,
    };
    try {
      const saved = filterForm.id ? await savedFilters.update.mutateAsync({ id: filterForm.id, updatedAt: activeFilter?.updatedAt ?? null, ...body }) : await savedFilters.create.mutateAsync(body);
      setActiveFilter(saved);
      setFilterForm(null);
      void message.success(t('users.filters.saved', { name: saved.name }));
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  const confirmDeleteFilter = (f: UserFilter) =>
    modal.confirm({
      title: t('users.filters.deleteTitle', { name: f.name }),
      content: t('users.filters.deleteBody'),
      okText: t('users.filters.delete'),
      okButtonProps: { danger: true },
      cancelText: t('home.cancel'),
      onOk: async () => {
        try {
          await savedFilters.remove.mutateAsync(f.id);
          applyFilter(undefined);
        } catch (e) {
          void message.error(errorText(t, e));
        }
      },
    });
  const roles = useRoles(view === 'admins' && can(me, 'RolesRead'));
  const domains = useDomains();
  const caps = useCapabilities();
  const licenseOptions = useLicenseOptions();
  const m = useUserMutations();
  const writable = can(me, 'UsersWrite');
  const hasMail = (licenseOptions.data?.options ?? []).some((o) => o.product === 'MAIL');

  const resetPaging = () => {
    setCursors([null]);
    setSelected([]);
  };
  // A bulk action acts on the people in view: a choice made on another page would no longer be seen.
  const turnPage = (next: (string | null)[]) => {
    setCursors(next);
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
          <>
            <Button type="link" className="ba-link-cell" onClick={() => navigate(`/users/${r.id}`)}>
              {v}
            </Button>
            {priority.ids.has(r.id) && <Tag color="processing">{t('users.priority.tag')}</Tag>}
          </>
        ),
      },
      { title: t('users.col.userPrincipalName'), dataIndex: 'userPrincipalName' },
      {
        title: t('users.col.licenses'),
        dataIndex: 'licenses',
        render: (v: string[]) => (v.length === 0 ? <Typography.Text type="secondary" className="ba-words">{t('users.unlicensed')}</Typography.Text> : v.map((s) => <Tag key={s}>{s}</Tag>)),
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
  }, [columns, me.locale, me.timeZone, navigate, priority.ids, t]);

  const runBulk = async (action: string, extraSku?: string, oldSku?: string, toDomain?: string) => {
    try {
      const op = await m.bulk.mutateAsync({ action, userIds: selected, sku: extraSku, fromSku: oldSku, domain: toDomain });
      setOperationId(op.id);
      setSelected([]);
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  const markPriority = async (add: boolean) => {
    try {
      await priority.change.mutateAsync({ userIds: selected, add });
      void message.success(t(add ? 'users.priority.added' : 'users.priority.removed', { count: selected.length }));
      setSelected([]);
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  const confirmBlock = () =>
    modal.confirm({
      title: t('users.bulk.blockTitle', { count: selected.length }),
      content: t('users.bulk.blockBody'),
      okText: t('users.block'),
      okButtonProps: { danger: true },
      cancelText: t('home.cancel'),
      onOk: () => runBulk('block'),
    });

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
      <Typography.Title level={1} className="ba-h1">
        {t(view === 'guests' ? 'nav.users.guests' : 'nav.users.active')}
      </Typography.Title>
      {unitsOnly && <Alert type="info" showIcon className="ba-gap" title={t('users.units.notice', { units: (me.units ?? []).map((u) => u.name).join(', ') })} />}
      <FittingTabs
        label={t('users.viewLabel')}
        activeKey={view}
        onChange={changeView}
        items={[...userViews, ...filterViews.filter((v) => v === view)].map((v) => ({ key: v, label: t(`users.view.${v}`) }))}
      />
      <div className="ba-command-row">
      {/* As in the Microsoft 365 admin center: choosing people puts what can be done to them in the place of the list's commands. */}
      {selected.length > 0 ? (
        <Space wrap size={4} className="ba-toolbar ba-commands" role="group" aria-label={t('users.bulk.actions', { count: selected.length })}>
          <GatedButton
            icon={<KeyOutlined />}
            capability={caps.data?.resetPassword}
            disabled={!canInUnits(me, 'UsersResetPassword') || selected.length > 20}
            title={selected.length > 20 ? t('users.bulkPw.max') : undefined}
            onClick={() => setResetting({ people: rows.filter((r) => selected.includes(r.id)).map((r) => ({ value: r.id, label: r.displayName })) })}
          >
            {t('users.resetPassword')}
          </GatedButton>
          <Dropdown
            trigger={['click']}
            disabled={!can(me, 'LicensesWrite')}
            menu={{
              items: (['assignLicense', 'removeLicense', 'replaceLicense'] as const).map((k) => ({ key: k, label: t(`users.bulk.${k}`) })),
              onClick: ({ key }) => {
                // Nothing chosen from an earlier use: "Remove" would open ready to take away the license just given.
                setSku(undefined);
                setFromSku(undefined);
                setBulkSku({ action: key as 'assignLicense' | 'removeLicense' | 'replaceLicense' });
              },
            }}
          >
            <Button icon={<SafetyCertificateOutlined />}>{t('users.bulk.licenses')}</Button>
          </Dropdown>
          <Dropdown
            trigger={['click']}
            menu={{
              items: [
                { key: 'changeDomain', label: t('users.bulk.changeDomain'), disabled: !writable },
                {
                  key: 'block',
                  label: caps.data?.block.awaitingRequest ? `${t('users.block')} — ${t('state.AwaitingBlueId', { request: caps.data.block.awaitingRequest })}` : t('users.block'),
                  disabled: !caps.data?.block.available,
                },
                ...(priority.canEdit
                  ? [
                      { key: 'addPriority', label: t('users.priority.add'), disabled: selected.every((s) => priority.ids.has(s)) },
                      { key: 'removePriority', label: t('users.priority.remove'), disabled: !selected.some((s) => priority.ids.has(s)) },
                    ]
                  : []),
                { type: 'divider' },
                { key: 'delete', label: t('users.delete'), danger: true, disabled: !canInUnits(me, 'UsersWrite') },
              ],
              onClick: ({ key }) => {
                if (key === 'changeDomain') {
                  setNewDomain(undefined);
                  setChangingDomain(true);
                } else if (key === 'delete') confirmDelete();
                else if (key === 'addPriority' || key === 'removePriority') void markPriority(key === 'addPriority');
                else if (key === 'block') confirmBlock();
              },
            }}
          >
            <Button icon={<EllipsisOutlined />} aria-label={t('users.bulk.more')} title={t('users.bulk.more')} />
          </Dropdown>
          <Button icon={<CloseOutlined />} aria-label={`${t('users.bulk.count', { count: selected.length })}. ${t('users.bulk.clear')}`} onClick={() => setSelected([])}>
            {t('users.bulk.count', { count: selected.length })}
          </Button>
        </Space>
      ) : (
      <Space wrap size={4} className="ba-toolbar ba-commands">
        {canInUnits(me, 'UsersWrite') && (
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
            <Button icon={<FileTextOutlined />}>{t('users.templates.title')}</Button>
          </Dropdown>
        )}
        {writable && (
          <Button icon={<UploadOutlined />} onClick={() => setImporting(true)}>
            {t('users.import.title')}
          </Button>
        )}
        <ExportButton href={`/api/users/export?${exportQuery}&columns=displayName,userPrincipalName,licenses,accountEnabled,${columns.join(',')}`}>
          {t('users.export')}
        </ExportButton>
        <Button icon={<ReloadOutlined />} onClick={() => void list.refetch()} aria-label={t('users.refresh')} title={t('users.refresh')} />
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
      </Space>
      )}
        <Space wrap size={4} className="ba-commands">
        {!unitsOnly && (
          <Dropdown
            menu={{
              items: [
                ...filterViews.filter((v) => v !== 'mailboxUnlicensed' || hasMail).map((v) => ({ key: `view:${v}`, label: t(`users.view.${v}`) })),
                { type: 'divider' as const },
                ...(savedFilters.list.data ?? []).map((f) => ({ key: f.id, label: f.name })),
                ...((savedFilters.list.data ?? []).length > 0 ? [{ type: 'divider' as const }] : []),
                ...(activeFilter ? [{ key: '__clear', label: t('users.filters.clear') }] : []),
                ...(writable
                  ? [
                      { key: '__new', label: t('users.filters.saveNew') },
                      ...(activeFilter
                        ? [
                            { key: '__edit', label: t('users.filters.edit', { name: activeFilter.name }) },
                            { key: '__delete', label: t('users.filters.delete'), danger: true },
                          ]
                        : []),
                    ]
                  : []),
              ],
              onClick: ({ key }) => {
                if (key.startsWith('view:')) changeView(key.slice(5));
                else if (key === '__clear') applyFilter(undefined);
                else if (key === '__new') setFilterForm({ name: '' });
                else if (key === '__edit' && activeFilter) setFilterForm({ id: activeFilter.id, name: activeFilter.name });
                else if (key === '__delete' && activeFilter) confirmDeleteFilter(activeFilter);
                else applyFilter(savedFilters.list.data?.find((f) => f.id === key));
              },
            }}
          >
            <Button icon={<FilterOutlined />}>{activeFilter ? t('users.filters.active', { name: activeFilter.name }) : t('users.filters.title')}</Button>
          </Dropdown>
        )}
        <Input.Search
          key={`search-${inputsKey}`}
          defaultValue={search}
          allowClear
          className="ba-search-inline"
          placeholder={t('users.search')}
          aria-label={t('users.search')}
          onSearch={(v) => {
            setSearch(v.trim());
            resetPaging();
          }}
        />
        </Space>
      </div>
      <Space wrap className="ba-toolbar">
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
          notFoundContent={pickerText(t, domains, domains.data?.ok)}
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
        <Input.Search
          key={`department-${inputsKey}`}
          defaultValue={department}
          allowClear
          className="ba-filter-text"
          maxLength={128}
          aria-label={t('users.filter.department')}
          placeholder={t('users.filter.department')}
          onSearch={(v) => {
            setDepartment(v.trim());
            resetPaging();
          }}
        />
        <Input.Search
          key={`jobTitle-${inputsKey}`}
          defaultValue={jobTitle}
          allowClear
          className="ba-filter-text"
          maxLength={128}
          aria-label={t('users.filter.jobTitle')}
          placeholder={t('users.filter.jobTitle')}
          onSearch={(v) => {
            setJobTitle(v.trim());
            resetPaging();
          }}
        />
        <Select
          allowClear
          className="ba-filter-select"
          aria-label={t('users.filter.source')}
          placeholder={t('users.filter.source')}
          value={source}
          onChange={(v?: string) => {
            setSource(v);
            resetPaging();
          }}
          options={userSources.map((v) => ({ value: v, label: t(`users.source.${v}`) }))}
        />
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
        <Popover
          trigger="click"
          placement="bottomLeft"
          content={
            <Space orientation="vertical" className="ba-filter-pane">
              <Input.Search
                key={`office-${inputsKey}`}
                defaultValue={office}
                allowClear
                maxLength={128}
                aria-label={t('users.filter.office')}
                placeholder={t('users.filter.office')}
                onSearch={(v) => {
                  setOffice(v.trim());
                  resetPaging();
                }}
              />
              <Select
                allowClear
                className="ba-full"
                aria-label={t('users.filter.signIn')}
                placeholder={t('users.filter.signIn')}
                value={signIn}
                onChange={(v?: string) => {
                  setSignIn(v);
                  resetPaging();
                }}
                options={['allowed', 'blocked'].map((v) => ({ value: v, label: t(`users.filter.signInValue.${v}`) }))}
              />
              <Select
                allowClear
                showSearch
                optionFilterProp="label"
                className="ba-full"
                aria-label={t('users.filter.sku')}
                placeholder={t('users.filter.sku')}
                value={heldSku}
                onChange={(v?: string) => {
                  setHeldSku(v);
                  resetPaging();
                }}
                notFoundContent={pickerText(t, licenseOptions)}
                options={(licenseOptions.data?.options ?? []).map((o) => ({ value: o.sku, label: `${o.productName ?? o.product} — ${o.sku}` }))}
              />
            </Space>
          }
        >
          <Button icon={<FilterOutlined />}>{moreFilters ? t('users.filter.moreActive', { count: moreFilters }) : t('users.filter.more')}</Button>
        </Popover>
        {!unitsOnly && (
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
        )}
      </Space>
      {data && !data.ok && <SourceState result={data} systemName={t(`systems.${data.system}`)} onRetry={() => void list.refetch()} />}
      {list.isError && <SourceState result={{ state: 'Unavailable', system: 'ID' }} systemName={t('systems.ID')} onRetry={() => void list.refetch()} />}
      <ListCut show={list.data?.more} text={t('users.cut', { count: rows.length })} />
      {/* Scrolls in a wrapper, not with scroll.x: Ant Design would copy "select all" into a hidden measuring row (axe aria-hidden-focus). */}
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
        <Table<UserRow>
          rowKey="id"
          size="middle"
          loading={list.isFetching}
          columns={cols}
          dataSource={rows}
          // Priority accounts, license errors and mailboxes without a license come whole, thousands perhaps: those are paged here.
          pagination={cursors.length === 1 && !list.data?.nextCursor ? { pageSize: 50, hideOnSinglePage: true, showSizeChanger: false } : false}
          rowSelection={selection}
          // Nothing is claimed when the list did not come (said above).
          locale={list.isError || (data && !data.ok) ? { emptyText: '–' } : undefined}
        />
      </div>
      <Space className="ba-pager">
        {list.data?.count != null && <Typography.Text type="secondary">{t('users.total', { count: list.data.count })}</Typography.Text>}
        <Button disabled={cursors.length <= 1} onClick={() => turnPage(cursors.slice(0, -1))}>
          {t('common.previous')}
        </Button>
        <Button disabled={!list.data?.nextCursor || list.isPlaceholderData} onClick={() => turnPage([...cursors, list.data!.nextCursor])}>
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
              notFoundContent={pickerText(t, licenseOptions)}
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
          notFoundContent={pickerText(t, licenseOptions)}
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
          notFoundContent={pickerText(t, domains, domains.data?.ok)}
          options={(domains.data?.ok ? (domains.data.value ?? []) : []).filter((d) => d.verified).map((d) => ({ value: d.name, label: d.unicodeName ?? d.name }))}
        />
      </Modal>
      <Modal
        open={filterForm !== null}
        title={filterForm?.id ? t('users.filters.edit', { name: activeFilter?.name ?? '' }) : t('users.filters.saveNew')}
        okText={t('common.save')}
        cancelText={t('home.cancel')}
        okButtonProps={{ disabled: !filterForm?.name.trim(), loading: savedFilters.create.isPending || savedFilters.update.isPending }}
        onCancel={() => setFilterForm(null)}
        onOk={() => void saveFilter()}
      >
        <Typography.Paragraph type="secondary">{t('users.filters.help')}</Typography.Paragraph>
        <Input
          aria-label={t('users.filters.name')}
          placeholder={t('users.filters.name')}
          maxLength={64}
          value={filterForm?.name ?? ''}
          onChange={(e) => setFilterForm((f) => (f ? { ...f, name: e.target.value } : f))}
        />
      </Modal>
      {adding && (
        <AddUserWizard
          me={me}
          template={template}
          onClose={() => {
            setAdding(false);
            setTemplate(undefined);
          }}
          onOpenUser={(id) => navigate(`/users/${id}`)}
        />
      )}
      {resetting && (
        <BulkResetPasswordDialog
          userIds={resetting.people.map((p) => p.value)}
          names={resetting.mustChange === undefined ? undefined : resetting.people.map((p) => p.label)}
          mustChange={resetting.mustChange}
          onLeave={(mustChange) => resetDraft.keep({ people: resetting.people, mustChange })}
          onClose={() => setResetting(undefined)}
        />
      )}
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
