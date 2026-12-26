import { useState } from 'react';
import { App, Button, List, Modal, Popconfirm, Select, Space, Tag, Typography } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useGroupMembers, useGroups } from '../../api/groups';
import type { DirectoryGroup } from '../../api/users';
import { errorText } from '../../components/Gated';
import { pickerText } from '../../components/Loaded';

/**
 * One person's groups from their panel (as "Manage groups" in the Microsoft 365 admin center): add them to a group or take them
 * out, without going to each group. Dynamic groups are left out — their rule decides who is in them.
 */
export function UserGroupsDialog({ userId, userName, groups, onClose }: { userId: string; userName: string; groups: DirectoryGroup[]; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const qc = useQueryClient();
  const members = useGroupMembers();
  const [search, setSearch] = useState('');
  const [picked, setPicked] = useState<{ id: string; name: string }>();
  const found = useGroups('', search, null);
  const current = new Set(groups.map((g) => g.id));
  const list = found.data?.groups.ok ? (found.data.groups.value ?? []) : [];
  const options = list
    .filter((g) => g.membership !== 'DYNAMIC' && !current.has(g.id))
    .map((g) => ({ value: g.id, label: g.mail ? `${g.displayName} (${g.mail})` : g.displayName }));
  const refresh = () => void qc.invalidateQueries({ queryKey: ['user', userId] });

  const add = async () => {
    if (!picked) return;
    try {
      await members.add.mutateAsync({ groupId: picked.id, type: 'user', id: userId });
      setPicked(undefined);
      refresh();
      void message.success(t('users.panel.groupAdded', { group: picked.name }));
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  const remove = async (g: DirectoryGroup) => {
    try {
      await members.remove.mutateAsync({ groupId: g.id, id: userId });
      refresh();
      void message.success(t('users.panel.groupRemoved', { group: g.displayName }));
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  return (
    <Modal open title={t('users.panel.groupsTitle', { name: userName })} onCancel={onClose} footer={<Button onClick={onClose}>{t('common.close')}</Button>}>
      <Space orientation="vertical" className="ba-full">
        <Space.Compact block>
          <Select
            showSearch
            className="ba-full"
            aria-label={t('users.panel.findGroup')}
            placeholder={t('users.panel.findGroup')}
            value={picked?.id}
            // The name is kept with the choice: the list changes once the search box is empty again.
            onChange={(id: string) => setPicked({ id, name: list.find((g) => g.id === id)?.displayName ?? id })}
            onSearch={setSearch}
            filterOption={false}
            loading={found.isFetching}
            options={options}
            notFoundContent={pickerText(t, found, found.data?.groups.ok)}
          />
          <Button type="primary" disabled={!picked} loading={members.add.isPending} onClick={() => void add()}>
            {t('users.panel.addToGroup')}
          </Button>
        </Space.Compact>
        <List
          bordered
          size="small"
          dataSource={groups}
          locale={{ emptyText: t('common.none') }}
          renderItem={(g) => (
            <List.Item
              actions={
                // Its rule decides who is in a dynamic group: BlueID refuses to take someone out.
                g.membership === 'DYNAMIC'
                  ? [<Tag key="dynamic">{t('groups.membership.DYNAMIC')}</Tag>]
                  : [
                      <Popconfirm
                        key="remove"
                        title={t('users.panel.removeFromGroupConfirm', { name: userName, group: g.displayName })}
                        okText={t('users.panel.remove')}
                        cancelText={t('home.cancel')}
                        okButtonProps={{ danger: true }}
                        onConfirm={() => remove(g)}
                      >
                        <Button size="small" danger loading={members.remove.isPending && members.remove.variables?.groupId === g.id} aria-label={t('users.panel.removeFromGroup', { group: g.displayName })}>
                          {t('users.panel.remove')}
                        </Button>
                      </Popconfirm>,
                    ]
              }
            >
              <Typography.Text>{g.displayName}</Typography.Text>
            </List.Item>
          )}
        />
      </Space>
    </Modal>
  );
}
