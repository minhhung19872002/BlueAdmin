import { App, Button, Drawer, Form, Input } from 'antd';
import { useTranslation } from 'react-i18next';
import { useUserMutations, type DirectoryUser } from '../../api/users';
import { errorText } from '../../components/Gated';

export const profileFields = [
  'displayName', 'givenName', 'familyName', 'jobTitle', 'department', 'office', 'mobilePhone', 'businessPhone', 'employeeId', 'usageLocation',
  // BlueID 1.30 (B-24): saved only while the organization turns them on (Settings › Security & privacy).
  'pronouns', 'namePronunciation',
] as const;
const maxLength: Partial<Record<(typeof profileFields)[number], number>> = { usageLocation: 2, pronouns: 40, namePronunciation: 100 };
type ProfileField = (typeof profileFields)[number];

export const profileValue = (user: DirectoryUser, field: ProfileField) => (user[field] as string | null) ?? '';

/** "Manage contact information" on a person's Account tab. */
export function ContactInfoDrawer({ user, etag, onClose }: { user: DirectoryUser; etag: string; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const m = useUserMutations();

  const save = async (values: Record<ProfileField, string>) => {
    const changes = Object.fromEntries(
      profileFields.filter((f) => (values[f] ?? '') !== profileValue(user, f)).map((f) => [f, values[f] === '' ? null : values[f]]),
    );
    if (Object.keys(changes).length === 0) return onClose();
    try {
      await m.update.mutateAsync({ id: user.id, etag, changes });
      void message.success(t('common.saved'));
      onClose();
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  return (
    <Drawer open size={560} onClose={onClose} title={t('users.panel.manageContact')} destroyOnHidden>
      <Form
        layout="vertical"
        initialValues={Object.fromEntries(profileFields.map((f) => [f, profileValue(user, f)]))}
        onFinish={(v: Record<ProfileField, string>) => void save(v)}
      >
        <div className="ba-form-grid">
          {profileFields.map((f) => (
            <Form.Item key={f} name={f} label={t(`users.field.${f}`)} rules={f === 'displayName' ? [{ required: true, message: t('users.required') }] : []}>
              <Input maxLength={maxLength[f] ?? 256} />
            </Form.Item>
          ))}
        </div>
        <Button type="primary" htmlType="submit" loading={m.update.isPending}>
          {t('home.save')}
        </Button>
      </Form>
    </Drawer>
  );
}
