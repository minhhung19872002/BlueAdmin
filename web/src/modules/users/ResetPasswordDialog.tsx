import { useState } from 'react';
import { Alert, App, Button, Checkbox, Form, Input, Modal, Radio, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useUserMutations } from '../../api/users';
import { ApiError, signInUrl } from '../../api/client';
import { errorText } from '../../components/Gated';

/**
 * Password reset (spec 6.2, BlueID contract 1.23 8.7): BlueID makes a password or the admin types one. A generated password is shown here
 * once — it is in no cache and BlueAdmin keeps it nowhere; BlueID does not mail it (D56), so the admin hands it over.
 */
export function ResetPasswordDialog({ userId, name, onClose }: { userId: string; name: string; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const m = useUserMutations();
  const [form] = Form.useForm<{ mode: 'generate' | 'type'; password?: string; mustChange: boolean }>();
  const mode = Form.useWatch('mode', form);
  const [shown, setShown] = useState<string | null>(null);

  const submit = async (v: { mode: 'generate' | 'type'; password?: string; mustChange: boolean }) => {
    try {
      const r = await m.resetPassword.mutateAsync({ id: userId, password: v.mode === 'type' ? v.password : undefined, mustChange: v.mustChange });
      if (r.password) setShown(r.password);
      else {
        void message.success(t('users.resetPw.done'));
        onClose();
      }
    } catch (e) {
      if (e instanceof ApiError && e.code === 'reauth_required') {
        window.location.assign(signInUrl(undefined, true));
        return;
      }
      void message.error(errorText(t, e));
    }
  };

  // Shown only now: a click beside the window must not lose it.
  if (shown) {
    return (
      <Modal
        open
        title={t('users.resetPw.title', { name })}
        onOk={onClose}
        onCancel={onClose}
        okText={t('users.resetPw.close')}
        footer={(_, { OkBtn }) => (
          <>
            <Button onClick={() => window.print()}>{t('users.wizard.print')}</Button>
            <OkBtn />
          </>
        )}
        mask={{ closable: false }}
        destroyOnHidden
      >
        <div className="ba-print-area">
          <Alert type="warning" showIcon title={t('users.resetPw.once')} className="ba-gap" />
          <Typography.Paragraph strong>{name}</Typography.Paragraph>
          <Typography.Paragraph copyable={{ text: shown }} code>
            {shown}
          </Typography.Paragraph>
        </div>
      </Modal>
    );
  }
  return (
    <Modal
      open
      title={t('users.resetPw.title', { name })}
      okText={t('users.resetPassword')}
      cancelText={t('home.cancel')}
      onOk={() => form.submit()}
      onCancel={onClose}
      confirmLoading={m.resetPassword.isPending}
      destroyOnHidden
    >
      <Form form={form} layout="vertical" initialValues={{ mode: 'generate', mustChange: true }} onFinish={(v) => void submit(v)}>
        <Form.Item name="mode">
          <Radio.Group>
            <Radio value="generate">{t('users.resetPw.generate')}</Radio>
            <Radio value="type">{t('users.resetPw.type')}</Radio>
          </Radio.Group>
        </Form.Item>
        {mode === 'type' && (
          <Form.Item name="password" label={t('users.resetPw.password')} rules={[{ required: true, message: t('users.resetPw.required') }]}>
            <Input.Password maxLength={256} autoComplete="new-password" />
          </Form.Item>
        )}
        <Form.Item name="mustChange" valuePropName="checked">
          <Checkbox>{t('users.resetPw.mustChange')}</Checkbox>
        </Form.Item>
        <Typography.Text type="secondary">{t('users.resetPw.noMail')}</Typography.Text>
      </Form>
    </Modal>
  );
}
