import { Alert, App, Form, Modal, Select, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useUserMutations } from '../../api/users';
import { errorText } from '../../components/Gated';

/** Emails the user name and the sign-in address of a person just added (docs/11 M-063); the password is given another way. */
export function SignInInfoDialog({ user, onClose }: { user: { id: string; displayName: string }; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const send = useUserMutations().sendSignInInfo;
  const [form] = Form.useForm<{ emails: string[] }>();
  return (
    <Modal
      open
      title={t('users.signInInfo.title', { name: user.displayName })}
      okText={t('users.signInInfo.send')}
      cancelText={t('home.cancel')}
      confirmLoading={send.isPending}
      onCancel={onClose}
      onOk={() => form.submit()}
    >
      <Typography.Paragraph>{t('users.signInInfo.help')}</Typography.Paragraph>
      <Alert className="ba-gap" type="info" showIcon title={t('users.signInInfo.noPassword')} />
      <Form
        form={form}
        layout="vertical"
        requiredMark={false}
        onFinish={(v) =>
          void send.mutateAsync({ id: user.id, emails: v.emails }).then(
            () => {
              void message.success(t('users.signInInfo.sent'));
              onClose();
            },
            (e: unknown) => void message.error(errorText(t, e)),
          )
        }
      >
        <Form.Item name="emails" label={t('messages.shareTo')} rules={[{ required: true, message: t('users.required') }]}>
          <Select mode="tags" tokenSeparators={[',', ' ', ';']} maxCount={10} open={false} aria-label={t('messages.shareTo')} />
        </Form.Item>
      </Form>
    </Modal>
  );
}
