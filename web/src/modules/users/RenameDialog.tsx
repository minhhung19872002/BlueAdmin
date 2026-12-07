import { App, Form, Input, Modal, Select, Space, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useDomains, useUserMutations } from '../../api/users';
import { errorText } from '../../components/Gated';

/** A new user name on a verified domain (POST /admin/v1/users/{id}/rename, contract 1.23); the old name stays as an address. */
export function RenameDialog({ userId, name, upn, onClose }: { userId: string; name: string; upn: string; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const m = useUserMutations();
  const domains = useDomains();
  const verified = domains.data?.ok ? (domains.data.value ?? []) : [];
  const [local, domain] = upn.split('@');
  const [form] = Form.useForm<{ userNameLocalPart: string; domain: string }>();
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
        <Form.Item label={t('users.field.userName')} required>
          <Space.Compact block>
            <Form.Item name="userNameLocalPart" noStyle rules={[{ required: true, message: t('users.required') }, { pattern: /^[A-Za-z0-9][A-Za-z0-9._%+'-]*$/, message: t('error.user_name_invalid') }]}>
              <Input aria-label={t('users.field.userName')} />
            </Form.Item>
            <Form.Item name="domain" noStyle>
              <Select
                aria-label={t('users.field.domain')}
                className="ba-domain-select"
                loading={domains.isPending}
                options={verified.map((d) => ({ value: d.name, label: `@${d.unicodeName ?? d.name}` }))}
              />
            </Form.Item>
          </Space.Compact>
        </Form.Item>
      </Form>
    </Modal>
  );
}
