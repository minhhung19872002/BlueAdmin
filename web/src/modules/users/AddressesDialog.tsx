import { App, Button, Form, List, Modal, Space, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useUserMutations, type DirectoryUser } from '../../api/users';
import { errorText } from '../../components/Gated';
import { AddressInput, type AddressParts } from './AddressInput';

/**
 * "Manage username and email" of the Microsoft 365 admin center (docs/11 M-079, M-124): the extra addresses (aliases) of a person or a
 * shared mailbox, room or equipment. BlueID holds them (contract 8.7) and mail to any of them reaches the same account.
 */
export function AddressesDialog({ user, onClose }: { user: DirectoryUser; onClose: () => void }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const m = useUserMutations();
  const [form] = Form.useForm<AddressParts>();
  const name = user.displayName || user.userPrincipalName;

  const add = async (v: AddressParts) => {
    try {
      await m.addAlias.mutateAsync({ id: user.id, ...v });
      form.resetFields(['userNameLocalPart']);
      void message.success(t('users.addresses.added', { address: `${v.userNameLocalPart}@${v.domain}` }));
    } catch (e) {
      void message.error(errorText(t, e));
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
          await m.removeAlias.mutateAsync({ id: user.id, address });
          void message.success(t('users.addresses.removed', { address }));
        } catch (e) {
          void message.error(errorText(t, e));
        }
      },
    });

  return (
    <Modal open title={t('users.addresses.title', { name })} onCancel={onClose} footer={<Button onClick={onClose}>{t('common.close')}</Button>}>
      <Space orientation="vertical" className="ba-full">
        <Typography.Text type="secondary">{t('users.addresses.help')}</Typography.Text>
        <List
          bordered
          size="small"
          dataSource={user.addresses ?? []}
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
        <Form form={form} name="alias" layout="vertical" initialValues={{ domain: user.userPrincipalName.split('@')[1] }} onFinish={(v) => void add(v)}>
          <AddressInput label={t('users.addresses.new')} domainLabel={t('users.field.domain')} />
          <Button htmlType="submit" type="primary" loading={m.addAlias.isPending}>
            {t('users.addresses.add')}
          </Button>
        </Form>
      </Space>
    </Modal>
  );
}
