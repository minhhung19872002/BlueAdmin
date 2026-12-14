import { useState } from 'react';
import { App, Button, List, Modal, Select, Space, Typography } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useGroupMembers, useGroups } from '../../api/groups';
import type { DirectoryGroup } from '../../api/users';
import { errorText } from '../../components/Gated';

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
  const [picked, setPicked] = useState<string>();
  const found = useGroups('', search, null);
  const current = new Set(groups.map((g) => g.id));
  const list = found.data?.groups.ok ? (found.data.groups.value ?? []) : [];
  const options = list
    .filter((g) => g.membership !== 'DYNAMIC' && !current.has(g.id))
    .map((g) => ({ value: g.id, label: g.mail ? `${g.displayName} (${g.mail})` : g.displayName }));
  const refresh = () => void qc.invalidateQueries({ queryKey: ['user', userId] });

  const add = async () => {
    if (!picked) return;
    const name = list.find((g) => g.id === picked)?.displayName ?? picked;
    try {
      await members.add.mutateAsync({ groupId: picked, type: 'user', id: userId });
      setPicked(undefined);
      refresh();
      void message.success(t('users.panel.groupAdded', { group: name }));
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
            value={picked}
            onChange={setPicked}
            onSearch={setSearch}
            filterOption={false}
            loading={found.isFetching}
            options={options}
            notFoundContent={found.isFetching ? undefined : t('common.none')}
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
              actions={[
                <Button key="remove" size="small" danger loading={members.remove.isPending && members.remove.variables?.groupId === g.id} onClick={() => void remove(g)} aria-label={t('users.panel.removeFromGroup', { group: g.displayName })}>
                  {t('users.panel.remove')}
                </Button>,
              ]}
            >
              <Typography.Text>{g.displayName}</Typography.Text>
            </List.Item>
          )}
        />
      </Space>
    </Modal>
  );
}
