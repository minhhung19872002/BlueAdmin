import { useState, type ReactNode } from 'react';
import { App, Button, List, Modal, Popconfirm, Select, Space, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { ApiError, signInUrl } from '../../api/client';
import { useRoleAdmin, useRoles } from '../../api/groups';
import { errorText } from '../../components/Gated';
import { Loaded } from '../../components/Loaded';

type Held = { id: string; role: string; scope: string; groupId?: string | null; groupName?: string | null };

/**
 * One person's admin roles from their panel (as "Manage roles" in the Microsoft 365 admin center): assign a role or take one
 * away. BlueID decides who may assign what; roles limited to an organizational unit are changed on the Roles page,
 * and those that come from a group at the group.
 */
export function UserRolesDialog({ userId, userName, held, kept, notice, onLeave, onClose }: {
  userId: string;
  userName: string;
  held: Held[];
  /** The role chosen before a fresh sign-in. */
  kept?: string;
  notice?: ReactNode;
  /** Called with the chosen role just before going to sign in again. */
  onLeave: (role: string) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const roles = useRoles();
  const admin = useRoleAdmin();
  const [picked, setPicked] = useState(kept);
  const name = (code: string) => t(`roles.name.${code}`, { defaultValue: roles.data?.roles.find((r) => r.code === code)?.displayName ?? code });
  const heldCodes = new Set(held.filter((h) => !h.groupId).map((h) => h.role));
  const options = (roles.data?.roles ?? []).filter((r) => !heldCodes.has(r.code)).map((r) => ({ value: r.code, label: name(r.code) }));
  // A kept role may be held by now, or gone.
  const chosen = options.find((o) => o.value === picked)?.value;
  const canAssign = !!roles.data?.assign.available;

  const fail = (e: unknown) => {
    if (e instanceof ApiError && e.code === 'reauth_required') {
      if (chosen) onLeave(chosen);
      window.location.assign(signInUrl(undefined, true));
    } else void message.error(errorText(t, e));
  };

  const assign = async () => {
    if (!chosen) return;
    try {
      await admin.assign.mutateAsync({ role: chosen, userId });
      void message.success(t('users.panel.roleAssigned', { role: name(chosen) }));
      setPicked(undefined);
    } catch (e) {
      fail(e);
    }
  };

  const remove = async (h: Held) => {
    try {
      await admin.remove.mutateAsync(h.id);
      void message.success(t('users.panel.roleRemoved', { role: name(h.role) }));
    } catch (e) {
      fail(e);
    }
  };

  return (
    <Modal open title={t('users.panel.rolesTitle', { name: userName })} onCancel={onClose} footer={<Button onClick={onClose}>{t('common.close')}</Button>}>
      <Space orientation="vertical" className="ba-full">
        {chosen && notice}
        <Loaded query={roles} />
        {canAssign && (
          <Space.Compact block>
            <Select
              showSearch
              optionFilterProp="label"
              className="ba-full"
              aria-label={t('users.panel.pickRole')}
              placeholder={t('users.panel.pickRole')}
              value={chosen}
              onChange={setPicked}
              loading={roles.isPending}
              options={options}
            />
            <Button type="primary" disabled={!chosen} loading={admin.assign.isPending} onClick={() => void assign()}>
              {t('users.panel.assignRole')}
            </Button>
          </Space.Compact>
        )}
        <List
          bordered
          size="small"
          dataSource={held}
          locale={{ emptyText: t('common.none') }}
          renderItem={(h) => (
            <List.Item
              actions={
                canAssign && h.scope !== 'ORG_UNIT' && !h.groupId
                  ? [
                      <Popconfirm
                        key="remove"
                        title={t('roles.removeTitle', { role: name(h.role), name: userName })}
                        okText={t('users.panel.remove')}
                        cancelText={t('home.cancel')}
                        okButtonProps={{ danger: true }}
                        onConfirm={() => remove(h)}
                      >
                        <Button size="small" danger loading={admin.remove.isPending && admin.remove.variables === h.id} aria-label={t('users.panel.removeRole', { role: name(h.role) })}>
                          {t('users.panel.remove')}
                        </Button>
                      </Popconfirm>,
                    ]
                  : []
              }
            >
              <Space orientation="vertical" size={0}>
                <Typography.Text>{name(h.role)}</Typography.Text>
                {h.scope === 'ORG_UNIT' && <Typography.Text type="secondary">{t('users.panel.scoped')}</Typography.Text>}
                {h.groupId && <Typography.Text type="secondary">{t('roles.via', { group: h.groupName ?? h.groupId })}</Typography.Text>}
              </Space>
            </List.Item>
          )}
        />
      </Space>
    </Modal>
  );
}
