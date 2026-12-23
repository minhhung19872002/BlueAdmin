import { useState } from 'react';
import { App, Button, Form, List, Modal, Space, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useGroupAdmin, type Group } from '../../api/groups';
import { useUserMutations, type DirectoryUser } from '../../api/users';
import { errorText } from '../../components/Gated';
import { AddressInput, type AddressParts } from './AddressInput';

/**
 * "Manage username and email" of the Microsoft 365 admin center (docs/11 M-079, M-124): the extra addresses (aliases) of a person or a
 * shared mailbox, room or equipment. BlueID holds them (contract 8.7) and mail to any of them reaches the same account.
 */
export function AddressesDialog({ user, onClose }: { user: DirectoryUser; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useUserMutations();
  return (
    <AddressList
      name={user.displayName || user.userPrincipalName}
      addresses={user.addresses ?? []}
      domain={user.userPrincipalName.split('@')[1]}
      help={t('users.addresses.help')}
      onAdd={(v) => m.addAlias.mutateAsync({ id: user.id, ...v })}
      onRemove={(address) => m.removeAlias.mutateAsync({ id: user.id, address })}
      onClose={onClose}
    />
  );
}

/** The same for a group with mail (docs/11 M-113; BlueID contract 1.44). */
export function GroupAddressesDialog({ group, onClose }: { group: Group; onClose: () => void }) {
  const { t } = useTranslation();
  const admin = useGroupAdmin();
  return (
    <AddressList
      name={group.displayName}
      addresses={group.addresses ?? []}
      domain={group.mail?.split('@')[1]}
      help={t('groups.addressesHelp')}
      onAdd={(v) => admin.addAlias.mutateAsync({ id: group.id, mailLocalPart: v.userNameLocalPart, domain: v.domain })}
      onRemove={(address) => admin.removeAlias.mutateAsync({ id: group.id, address })}
      onClose={onClose}
    />
  );
}

interface AddressListProps {
  name: string;
  addresses: { address: string; type: string }[];
  domain?: string;
  help: string;
  onAdd: (v: AddressParts) => Promise<unknown>;
  onRemove: (address: string) => Promise<unknown>;
  onClose: () => void;
}

function AddressList({ name, addresses, domain, help, onAdd, onRemove, onClose }: AddressListProps) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const [adding, setAdding] = useState(false);
  const [form] = Form.useForm<AddressParts>();

  const add = async (v: AddressParts) => {
    setAdding(true);
    try {
      await onAdd(v);
      form.resetFields(['userNameLocalPart']);
      void message.success(t('users.addresses.added', { address: `${v.userNameLocalPart}@${v.domain}` }));
    } catch (e) {
      void message.error(errorText(t, e));
    } finally {
      setAdding(false);
    }
  };

  const remove = (address: string) =>
    modal.confirm({
      title: t('users.addresses.removeTitle', { address }),
      content: t('users.addresses.removeBody', { name }),
      okText: t('users.panel.remove'),
      okButtonProps: { danger: true },
      cancelText: t('home.cancel'),
      onOk: async () => {
        try {
          await onRemove(address);
          void message.success(t('users.addresses.removed', { address }));
        } catch (e) {
          void message.error(errorText(t, e));
        }
      },
    });

  return (
    <Modal open title={t('users.addresses.title', { name })} onCancel={onClose} footer={<Button onClick={onClose}>{t('common.close')}</Button>}>
      <Space orientation="vertical" className="ba-full">
        <Typography.Text type="secondary">{help}</Typography.Text>
        <List
          bordered
          size="small"
          dataSource={addresses}
          renderItem={(a) => (
            <List.Item
              actions={
                a.type === 'PRIMARY'
                  ? [<Tag key="primary">{t('users.addresses.primary')}</Tag>]
                  : [
                      <Button key="remove" size="small" danger onClick={() => remove(a.address)} aria-label={t('users.addresses.remove', { address: a.address })}>
                        {t('users.panel.remove')}
                      </Button>,
                    ]
              }
            >
              <Typography.Text>{a.address}</Typography.Text>
            </List.Item>
          )}
        />
        <Form form={form} name="alias" layout="vertical" initialValues={{ domain }} onFinish={(v) => void add(v)}>
          <AddressInput label={t('users.addresses.new')} domainLabel={t('users.field.domain')} />
          <Button htmlType="submit" type="primary" loading={adding}>
            {t('users.addresses.add')}
          </Button>
        </Form>
      </Space>
    </Modal>
  );
}
