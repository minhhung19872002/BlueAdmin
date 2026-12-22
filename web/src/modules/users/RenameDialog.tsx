import { App, Form, Modal, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useUserMutations } from '../../api/users';
import { errorText } from '../../components/Gated';
import { AddressInput, type AddressParts } from './AddressInput';

/** A new user name on a verified domain (POST /admin/v1/users/{id}/rename, contract 1.23); the old name stays as an address. */
export function RenameDialog({ userId, name, upn, onClose }: { userId: string; name: string; upn: string; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const m = useUserMutations();
  const [local, domain] = upn.split('@');
  const [form] = Form.useForm<AddressParts>();
  return (
    <Modal
      open
      title={t('users.rename.title', { name })}
      okText={t('users.rename.ok')}
      cancelText={t('home.cancel')}
      confirmLoading={m.rename.isPending}
      onOk={() => form.submit()}
      onCancel={onClose}
      destroyOnHidden
    >
      <Typography.Paragraph type="secondary">{t('users.rename.help', { upn })}</Typography.Paragraph>
      <Form
        form={form}
        name="rename"
        layout="vertical"
        initialValues={{ userNameLocalPart: local, domain }}
        onFinish={(v) =>
          void m.rename.mutateAsync({ id: userId, ...v }).then(
            () => {
              void message.success(t('common.saved'));
              onClose();
            },
            (e: unknown) => void message.error(errorText(t, e)),
          )
        }
      >
        <AddressInput label={t('users.field.userName')} domainLabel={t('users.field.domain')} />
      </Form>
    </Modal>
  );
}
