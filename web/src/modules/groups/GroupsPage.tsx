import { useState } from 'react';
import { Alert, App, Button, Drawer, Input, List, Popconfirm, Space, Segmented, Spin, Switch, Table, Tag, Typography } from 'antd';
import { DeleteOutlined, EditOutlined, PlusOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useWhen } from "../../app/when";
import { useNavigate, useParams } from 'react-router-dom';
import { useGroup, useGroupAdmin, useGroupExpiration, useGroupMembers, useGroups, type Group } from '../../api/groups';
import { can, type Me } from '../../api/me';
import { useLicenseOptions } from '../../api/users';
import { ExportButton } from '../../components/ExportButton';
import { ServicePlans } from '../../components/ServicePlans';
import { GroupAddressesDialog } from '../users/AddressesDialog';
import { GroupMail } from './GroupMail';
import { GroupParts } from './GroupParts';
import { CreateGroupDrawer, EditGroupModal } from './GroupForms';
import { Loaded } from '../../components/Loaded';
import { MemberPages } from '../../components/MemberPages';
import { SourceState } from '../../components/SourceState';
import { Fact, Facts } from '../../components/Facts';
import { FittingTabs } from '../../components/FittingTabs';
import { GatedButton, errorText } from '../../components/Gated';
import { UserPicker } from '../../components/UserPicker';
import { ErrorView } from '../../components/Pages';
import { formatDateTime } from '../../lib/format';
import { useAddLink } from '../../lib/useAddLink';

const types = ['', 'COLLABORATION', 'SECURITY', 'MAIL_SECURITY', 'DISTRIBUTION', 'DYNAMIC'];

/** Active teams and groups (spec 6.3). */
export function GroupsPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { id } = useParams();
  const [type, setType] = useState('');
  const [search, setSearch] = useState('');
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const [creating, setCreating] = useAddLink();
  // Groups nobody owns ("Ownerless groups" in the Microsoft 365 admin center, docs/11 M-108).
  const [ownerless, setOwnerless] = useState(false);
  const list = useGroups(type, search, cursors[cursors.length - 1], ownerless);
  const data = list.data;

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.groups.active')}
      </Typography.Title>
      {!can(me, 'GroupsRead') && <Alert type="info" showIcon className="ba-gap" title={t('groups.unitNotice', { units: (me.units ?? []).filter((u) => u.permissions.includes('GroupsRead')).map((u) => u.name).join(', ') })} />}
      {/* Segmented, not Tabs: Tabs add an overflow button inside the tablist on a phone, which screen readers cannot use (axe). */}
      <Segmented
        className="ba-gap ba-pivot"
        aria-label={t('groups.typeLabel')}
        value={type}
        onChange={(v) => {
          setType(v);
          setCursors([null]);
        }}
        options={types.map((k) => ({ value: k, label: t(`groups.type.${k || 'ALL'}`) }))}
      />
      <div className="ba-command-row">
      <Space wrap size={4} className="ba-toolbar ba-commands">
        <GatedButton type="primary" icon={<PlusOutlined />} capability={data?.capabilities.create} onClick={() => setCreating(true)}>
          {t('groups.add')}
        </GatedButton>
        <ExportButton href={`/api/groups/export?${new URLSearchParams({ type, search, ...(ownerless ? { ownerless: 'true' } : {}) }).toString()}`}>
          {t('groups.export')}
        </ExportButton>
        <label className="ba-switch-label">
          <Switch
            size="small"
            checked={ownerless}
            aria-label={t('groups.ownerless')}
            onChange={(v) => {
              setOwnerless(v);
              setCursors([null]);
            }}
          />{' '}
          {t('groups.ownerless')}
        </label>
      </Space>
        <Input.Search
          allowClear
          maxLength={200}
          className="ba-search-inline"
          placeholder={t('groups.search')}
          aria-label={t('groups.search')}
          onSearch={(v) => {
            setSearch(v.trim());
            setCursors([null]);
          }}
        />
      </div>
      {data && !data.groups.ok && <SourceState result={data.groups} systemName={t('systems.ID')} onRetry={() => void list.refetch()} />}
      <Loaded query={list}>
      {(!data || data.groups.ok) && (
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('nav.groups.active')}>
      <Table<Group>
        rowKey="id"
        loading={list.isFetching}
        pagination={false}
        dataSource={data?.groups.value ?? []}
        columns={[
          {
            title: t('groups.col.name'),
            dataIndex: 'displayName',
            render: (v: string, r) => (
              <Button type="link" className="ba-link-cell" onClick={() => navigate(`/groups/${r.id}`)}>
                {v}
              </Button>
            ),
          },
          { title: t('groups.col.mail'), dataIndex: 'mail' },
          { title: t('groups.col.type'), dataIndex: 'type', render: (v: string, r) => <Tag>{t(`groups.type.${r.membership === 'DYNAMIC' ? 'DYNAMIC' : v}`, { defaultValue: v })}</Tag> },
          { title: t('groups.col.visibility'), dataIndex: 'visibility', render: (v: string | null) => (v ? t(`groups.visibility.${v}`, { defaultValue: v }) : '') },
        ]}
      />
      </div>
      )}
      </Loaded>
      <Space className="ba-pager">
        <Button disabled={cursors.length <= 1} onClick={() => setCursors(cursors.slice(0, -1))}>
          {t('common.previous')}
        </Button>
        <Button disabled={list.isPlaceholderData || !data?.nextCursor} onClick={() => setCursors([...cursors, data!.nextCursor])}>
          {t('common.next')}
        </Button>
      </Space>
      {id && <GroupPanel key={id} me={me} id={id} onClose={() => navigate('/groups')} />}
      {creating && (
        <CreateGroupDrawer
          inUnits={!can(me, 'GroupsWrite')}
          mayGiveRoles={can(me, 'RolesWrite')}
          onClose={() => setCreating(false)}
          onCreated={(g) => {
            setCreating(false);
            navigate(`/groups/${g.id}`);
          }}
        />
      )}
    </div>
  );
}

function GroupPanel({ me, id, onClose }: { me: Me; id: string; onClose: () => void }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const [pages, setPages] = useState<(string | null)[]>([null]);
  const group = useGroup(id, pages[pages.length - 1]);
  const members = useGroupMembers();
  const admin = useGroupAdmin();
  // Licenses are given for the whole organization: an admin of some units does not see them.
  const wholeOrg = can(me, 'GroupsRead');
  const options = useLicenseOptions(wholeOrg);
  const [adding, setAdding] = useState<string>();
  const [owner, setOwner] = useState<string>();
  const [editing, setEditing] = useState(false);
  const [addresses, setAddresses] = useState(false);
  const [section, setSection] = useState('general');
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const d = group.data;
  const canEditMembers = !!d?.capabilities.members.available && d.group.membership !== 'DYNAMIC';

  const add = async () => {
    if (!adding) return;
    try {
      await members.add.mutateAsync({ groupId: id, type: 'user', id: adding });
      setAdding(undefined);
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  // Turning a license off takes it from everyone in the group at once: that is asked first.
  const setLicense = (sku: string, name: string, assign: boolean) => {
    const run = () => admin.license.mutateAsync({ id, sku, assign }).catch(fail);
    if (assign) void run();
    else
      modal.confirm({
        title: t('groups.removeLicenseTitle', { license: name, name: d?.group.displayName ?? '' }),
        content: t('groups.removeLicenseBody'),
        okText: t('groups.removeMember'),
        okButtonProps: { danger: true },
        cancelText: t('home.cancel'),
        onOk: run,
      });
  };

  return (
    <Drawer open size={640} onClose={onClose} title={d?.group.displayName ?? t('app.loading')}>
      {group.isPending && <Spin />}
      {group.isError && <ErrorView error={group.error} onRetry={() => void group.refetch()} />}
      {d && (
        <>
          <Space wrap>
            <Tag>{t(`groups.type.${d.group.membership === 'DYNAMIC' ? 'DYNAMIC' : d.group.type}`, { defaultValue: d.group.type })}</Tag>
            {d.group.mail && <Typography.Text copyable>{d.group.mail}</Typography.Text>}
          </Space>
          {addresses && <GroupAddressesDialog group={d.group} onClose={() => setAddresses(false)} />}
          <div className="ba-command-row">
            <Space wrap className="ba-commands">
              <GatedButton icon={<EditOutlined />} capability={d.capabilities.edit} onClick={() => setEditing(true)}>
                {t('groups.edit')}
              </GatedButton>
              <GatedButton
                capability={d.capabilities.delete}
                danger
                icon={<DeleteOutlined />}
                onClick={() =>
                  modal.confirm({
                    title: t('groups.deleteTitle', { name: d.group.displayName }),
                    content: t('groups.deleteBody'),
                    okText: t('groups.delete'),
                    okButtonProps: { danger: true },
                    cancelText: t('home.cancel'),
                    onOk: () => admin.remove.mutateAsync(id).then(onClose, fail),
                  })
                }
              >
                {t('groups.delete')}
              </GatedButton>
            </Space>
          </div>
          <FittingTabs
            label={t('users.panel.section')}
            activeKey={section}
            onChange={setSection}
            items={[
              {
                key: 'general',
                label: t('groups.general'),
                children: (
                  <>
                    <Facts>
                      <Fact label={t('groups.col.name')}>{d.group.displayName}</Fact>
                      <Fact
                        label={t('groups.col.mail')}
                        action={
                          d.capabilities.edit.available &&
                          !!d.group.addresses?.length && (
                            <Button size="small" type="link" onClick={() => setAddresses(true)}>
                              {t('users.addresses.open')}
                            </Button>
                          )
                        }
                      >
                        {d.group.addresses?.length ? d.group.addresses.map((a) => <div key={a.address}>{a.address}</div>) : (d.group.mail ?? t('common.none'))}
                      </Fact>
                      <Fact label={t('groups.owners')} action={<Button size="small" type="link" onClick={() => setSection('members')}>{t('groups.viewMembers')}</Button>}>
                        {d.owners.ok ? (
                          (d.owners.value ?? []).map((o) => o.displayName ?? o.id).join(', ') || t('common.none')
                        ) : (
                          <SourceState result={d.owners} systemName={t('systems.ID')} onRetry={() => void group.refetch()} />
                        )}
                      </Fact>
                      {d.group.visibility && <Fact label={t('groups.col.visibility')}>{t(`groups.visibility.${d.group.visibility}`, { defaultValue: d.group.visibility })}</Fact>}
                      {d.group.isAssignableToRole && <Fact label={t('groups.forRoles')}>{t('groups.forRolesFact')}</Fact>}
                      {d.group.allowGuests != null && <Fact label={t('groups.guests')}>{t(d.group.guestAccess === false ? 'groups.guestsOrgOff' : d.group.allowGuests ? 'groups.guestsOn' : 'groups.guestsOff')}</Fact>}
                      {d.orgUnitName && <Fact label={t('groups.unit')}>{d.orgUnitName}</Fact>}
                      {d.group.createdAt && <Fact label={t('users.col.createdAt')}>{formatDateTime(d.group.createdAt, me.locale, me.timeZone)}</Fact>}
                      <Fact wide label={t('groups.description')}>{d.group.description || t('common.none')}</Fact>
                    </Facts>
                    <GroupExpiry id={id} name={d.group.displayName} canRenew={d.capabilities.edit.available} />
                  </>
                ),
              },
              {
                key: 'members',
                label: t('groups.members'),
                children: (
                  <Space orientation="vertical" className="ba-full" size="middle">
                  <Typography.Title level={3} className="ba-h3">
                    {t('groups.owners')}
                  </Typography.Title>
                  {!d.owners.ok && <SourceState result={d.owners} systemName={t('systems.ID')} onRetry={() => void group.refetch()} />}
                  {d.capabilities.owners.available && (
                    <Space.Compact block>
                      <UserPicker value={owner} onChange={setOwner} label={t('groups.addOwner')} />
                      <Button
                        type="primary"
                        disabled={!owner}
                        loading={admin.addOwner.isPending}
                        onClick={() => void admin.addOwner.mutateAsync({ id, userId: owner! }).then(() => setOwner(undefined), fail)}
                      >
                        {t('groups.addOwner')}
                      </Button>
                    </Space.Compact>
                  )}
                  {d.owners.ok && (
                  <List
                    bordered
                    size="small"
                    dataSource={d.owners.value ?? []}
                    locale={{ emptyText: t('common.none') }}
                    renderItem={(o) => (
                      <List.Item
                        actions={
                          d.capabilities.owners.available
                            ? [
                                <Popconfirm
                                  key="r"
                                  title={t('groups.removeOwnerConfirm', { name: o.displayName ?? o.id })}
                                  okText={t('groups.removeMember')}
                                  cancelText={t('home.cancel')}
                                  onConfirm={() => admin.removeOwner.mutateAsync({ id, userId: o.id }).catch(fail)}
                                >
                                  <Button size="small" type="link" danger aria-label={t('orgUnits.removeName', { name: o.displayName ?? o.id })}>
                                    {t('groups.removeMember')}
                                  </Button>
                                </Popconfirm>,
                              ]
                            : []
                        }
                      >
                        {o.displayName ?? o.id}
                      </List.Item>
                    )}
                  />
                  )}
                  {d.capabilities.owners.awaitingRequest && <GatedButton capability={d.capabilities.owners}>{t('groups.editOwners')}</GatedButton>}
                  <Typography.Title level={3} className="ba-h3">
                    {t('groups.members')}
                  </Typography.Title>
                  {d.group.membership === 'DYNAMIC' && <Typography.Text type="secondary">{t('groups.dynamicHelp')}</Typography.Text>}
                  {canEditMembers && (
                    <Space.Compact block>
                      <UserPicker value={adding} onChange={setAdding} label={t('groups.addMember')} />
                      <Button type="primary" disabled={!adding} loading={members.add.isPending} onClick={() => void add()}>
                        {t('groups.addMember')}
                      </Button>
                    </Space.Compact>
                  )}
                  {!d.members.ok && <SourceState result={d.members} systemName={t('systems.ID')} onRetry={() => void group.refetch()} />}
                  {d.members.ok && (
                  <List
                    bordered
                    size="small"
                    dataSource={d.members.value ?? []}
                    pagination={(d.members.value ?? []).length > 50 && { pageSize: 50, showSizeChanger: false, size: 'small' }}
                    locale={{ emptyText: t('groups.noMembers') }}
                    renderItem={(m) => (
                      <List.Item
                        actions={
                          canEditMembers
                            ? [
                                <Popconfirm
                                  key="r"
                                  title={t('groups.removeMemberConfirm', { name: m.displayName ?? m.id })}
                                  okText={t('groups.removeMember')}
                                  cancelText={t('home.cancel')}
                                  onConfirm={() => members.remove.mutateAsync({ groupId: id, id: m.id }).catch((e: unknown) => void message.error(errorText(t, e)))}
                                >
                                  <Button size="small" type="link" danger aria-label={t('orgUnits.removeName', { name: m.displayName ?? m.id })}>
                                    {t('groups.removeMember')}
                                  </Button>
                                </Popconfirm>,
                              ]
                            : []
                        }
                      >
                        <List.Item.Meta title={m.displayName ?? m.id} description={m.mail} />
                        <Tag>{t(`groups.memberType.${m.type}`, { defaultValue: m.type })}</Tag>
                      </List.Item>
                    )}
                  />
                  )}
                  <MemberPages cursors={pages} next={d.membersNextCursor} busy={group.isPlaceholderData} empty={d.members.ok && (d.members.value ?? []).length === 0} onChange={setPages} />
                  </Space>
                ),
              },
              {
                key: 'mail',
                label: t('groups.mail.tab'),
                children: <GroupMail id={id} name={d.group.displayName} createdAt={d.group.createdAt} canEdit={can(me, 'GroupsWrite')} />,
              },
              {
                key: 'parts',
                label: t('groups.parts.tab'),
                children: <GroupParts id={id} me={me} />,
              },
              {
                key: 'licenses',
                label: t('groups.licenses'),
                children: (
                  <Space orientation="vertical" className="ba-full" size="middle">
                  <Typography.Text type="secondary">{t('groups.licensesHelp')}</Typography.Text>
                  {!d.licenses.ok && <SourceState result={d.licenses} systemName={t('systems.ID')} onRetry={() => void group.refetch()} />}
                  {d.licenses.ok && (
                    <Loaded query={options}>
                    <List
                      loading={options.isPending}
                      bordered
                      size="small"
                      dataSource={options.data?.options ?? []}
                      renderItem={(o) => (
                        <List.Item
                          actions={[
                            <Switch
                              key="s"
                              aria-label={`${o.productName ?? o.product} ${o.sku}`}
                              checked={(d.licenses.value ?? []).includes(o.sku)}
                              disabled={!d.capabilities.licenses.available}
                              loading={admin.license.isPending && admin.license.variables?.sku === o.sku}
                              onChange={(assign) => setLicense(o.sku, o.productName ?? o.product, assign)}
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
                                  plans={d.licensePlans?.find((l) => l.sku === o.sku)?.plans}
                                  off={d.licensePlans?.find((l) => l.sku === o.sku)?.disabledPlans ?? []}
                                  disabled={!d.capabilities.licenses.available || admin.licensePlans.isPending}
                                  onChange={(off) => void admin.licensePlans.mutateAsync({ id, sku: o.sku, disabledPlans: off }).catch(fail)}
                                />
                              </>
                            }
                          />
                        </List.Item>
                      )}
                    />
                    </Loaded>
                  )}
                  </Space>
                ),
              },
            ].filter((i) => (wholeOrg || (i.key !== 'licenses' && i.key !== 'mail' && i.key !== 'parts')) && (i.key !== 'mail' || !!d.group.mail) && (i.key !== 'parts' || d.group.type === 'COLLABORATION'))}
          />
          {editing && <EditGroupModal group={d.group} onClose={() => setEditing(false)} />}
        </>
      )}
    </Drawer>
  );
}

/** The group's expiry under the group policy (contract 1.28) and renewing it; nothing shows when the policy does not cover it. */
function GroupExpiry({ id, name, canRenew }: { id: string; name: string; canRenew: boolean }) {
  const { t } = useTranslation();
  const { day } = useWhen();
  const { message } = App.useApp();
  const e = useGroupExpiration(id);
  const v = e.get.data?.value;
  if (e.get.isError) return <Loaded query={e.get} />;
  // Unknown is not the same as "never expires"; an older BlueID without this answer stays quiet.
  if (e.get.data && !e.get.data.ok && e.get.data.state !== 'NotFound') return <SourceState result={e.get.data} systemName={t('systems.ID')} onRetry={() => void e.get.refetch()} />;
  if (!v?.covered || !v.expiresAt) return null;
  return (
    <Space wrap>
      <Typography.Text>{t('groupPolicy.expiresOn', { date: day(v.expiresAt) })}</Typography.Text>
      {canRenew && (
        <Button
          size="small"
          loading={e.renew.isPending}
          onClick={() =>
            e.renew
              .mutateAsync(name)
              .then(() => void message.success(t('groupPolicy.renewed')))
              .catch((err: unknown) => void message.error(errorText(t, err)))
          }
        >
          {t('groupPolicy.renew')}
        </Button>
      )}
    </Space>
  );
}
