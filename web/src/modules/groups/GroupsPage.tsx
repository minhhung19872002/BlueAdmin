import { useState } from 'react';
import { App, Button, Drawer, Input, List, Popconfirm, Space, Spin, Table, Tabs, Tag, Typography } from 'antd';
import { PlusOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import { useGroup, useGroupMembers, useGroups, type Group } from '../../api/groups';
import { SourceState } from '../../components/SourceState';
import { GatedButton, errorText } from '../../components/Gated';
import { UserPicker } from '../../components/UserPicker';
import { ErrorView } from '../../components/Pages';

const types = ['', 'SECURITY', 'MAIL_SECURITY', 'DISTRIBUTION', 'DYNAMIC'];

/** Active teams and groups (spec 6.3). */
export function GroupsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { id } = useParams();
  const [type, setType] = useState('');
  const [search, setSearch] = useState('');
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const list = useGroups(type, search, cursors[cursors.length - 1]);
  const data = list.data;

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.groups.active')}
      </Typography.Title>
      <Tabs
        activeKey={type}
        onChange={(v) => {
          setType(v);
          setCursors([null]);
        }}
        items={types.map((k) => ({ key: k, label: t(`groups.type.${k || 'ALL'}`) }))}
      />
      <Space wrap className="ba-toolbar">
        <GatedButton type="primary" icon={<PlusOutlined />} capability={data?.capabilities.create}>
          {t('groups.add')}
        </GatedButton>
        <Input.Search
          allowClear
          className="ba-search-inline"
          placeholder={t('groups.search')}
          aria-label={t('groups.search')}
          onSearch={(v) => {
            setSearch(v.trim());
            setCursors([null]);
          }}
        />
      </Space>
      {data && !data.groups.ok && <SourceState result={data.groups} systemName={t('systems.ID')} onRetry={() => void list.refetch()} />}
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
      <Space className="ba-pager">
        <Button disabled={cursors.length <= 1} onClick={() => setCursors(cursors.slice(0, -1))}>
          {t('common.previous')}
        </Button>
        <Button disabled={!data?.nextCursor} onClick={() => setCursors([...cursors, data!.nextCursor])}>
          {t('common.next')}
        </Button>
      </Space>
      {id && <GroupPanel id={id} onClose={() => navigate('/groups')} />}
    </div>
  );
}

function GroupPanel({ id, onClose }: { id: string; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const group = useGroup(id);
  const members = useGroupMembers();
  const [adding, setAdding] = useState<string>();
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

  return (
    <Drawer open width={640} onClose={onClose} title={d?.group.displayName ?? t('app.loading')}>
      {group.isPending && <Spin />}
      {group.isError && <ErrorView error={group.error} onRetry={() => void group.refetch()} />}
      {d && (
        <Space direction="vertical" className="ba-full" size="large">
          <Space wrap>
            <Tag>{t(`groups.type.${d.group.membership === 'DYNAMIC' ? 'DYNAMIC' : d.group.type}`, { defaultValue: d.group.type })}</Tag>
            {d.group.mail && <Typography.Text copyable>{d.group.mail}</Typography.Text>}
          </Space>
          <Space wrap>
            <GatedButton capability={d.capabilities.edit}>{t('groups.edit')}</GatedButton>
            <GatedButton capability={d.capabilities.delete} danger>
              {t('groups.delete')}
            </GatedButton>
          </Space>
          {d.group.membership === 'DYNAMIC' && <Typography.Text type="secondary">{t('groups.dynamicHelp')}</Typography.Text>}
          <Typography.Title level={3} className="ba-h3">
            {t('groups.members')}
          </Typography.Title>
          {canEditMembers && (
            <Space.Compact block>
              <UserPicker value={adding} onChange={setAdding} label={t('groups.addMember')} />
              <Button type="primary" disabled={!adding} loading={members.add.isPending} onClick={() => void add()}>
                {t('groups.addMember')}
              </Button>
            </Space.Compact>
          )}
          {!d.members.ok && <SourceState result={d.members} systemName={t('systems.ID')} onRetry={() => void group.refetch()} />}
          <List
            bordered
            size="small"
            dataSource={d.members.value ?? []}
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
                          <Button size="small" type="link" danger>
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
          <Typography.Title level={3} className="ba-h3">
            {t('groups.owners')}
          </Typography.Title>
          {!d.owners.ok && <SourceState result={d.owners} systemName={t('systems.ID')} onRetry={() => void group.refetch()} />}
          <List bordered size="small" dataSource={d.owners.value ?? []} locale={{ emptyText: t('common.none') }} renderItem={(o) => <List.Item>{o.displayName ?? o.id}</List.Item>} />
          <GatedButton capability={d.capabilities.owners}>{t('groups.editOwners')}</GatedButton>
        </Space>
      )}
    </Drawer>
  );
}
