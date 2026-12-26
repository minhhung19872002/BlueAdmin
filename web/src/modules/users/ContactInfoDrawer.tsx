import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { App, Button, Drawer, Form, Input } from 'antd';
import { useTranslation } from 'react-i18next';
import { useUserMutations, type DirectoryUser } from '../../api/users';
import { errorText } from '../../components/Gated';
import { useDiscardGuard } from '../../lib/useDiscardGuard';
import { countryCode, countryCodePattern } from '../../lib/userForm';

export const profileFields = [
  'displayName', 'givenName', 'familyName', 'jobTitle', 'department', 'office', 'mobilePhone', 'businessPhone', 'employeeId', 'usageLocation',
  // BlueID 1.30 (B-24): saved only while the organization turns them on (Settings › Security & privacy).
  'pronouns', 'namePronunciation',
] as const;
const maxLength: Partial<Record<(typeof profileFields)[number], number>> = { usageLocation: 2, pronouns: 40, namePronunciation: 100 };
type ProfileField = (typeof profileFields)[number];

export const profileValue = (user: DirectoryUser, field: ProfileField) => (user[field] as string | null) ?? '';

/** "Manage contact information" on a person's Account tab. */
export function ContactInfoDrawer({ onClose, ...props }: { user: DirectoryUser; etag: string; onClose: () => void }) {
  // The person as the form was filled: compared with a newer copy, fields someone else changed meanwhile would be written back.
  const [{ user, etag }] = useState({ user: props.user, etag: props.etag });
  const qc = useQueryClient();
  const { t } = useTranslation();
  const { message } = App.useApp();
  const m = useUserMutations();
  const guard = useDiscardGuard(onClose);

  const save = async (values: Record<ProfileField, string>) => {
    const changes = Object.fromEntries(
      profileFields.filter((f) => (values[f] ?? '') !== profileValue(user, f)).map((f) => [f, values[f] === '' ? null : values[f]]),
    );
    if (Object.keys(changes).length === 0) return guard.done();
    try {
      await m.update.mutateAsync({ id: user.id, etag, changes });
      void message.success(t('common.saved'));
      guard.done();
    } catch (e) {
      // Changed by someone else: opening the form again then shows the latest.
      void qc.invalidateQueries({ queryKey: ['user', user.id] });
      void message.error(errorText(t, e));
    }
  };

  return (
    <Drawer open size={560} onClose={guard.close} title={t('users.panel.manageContact')} destroyOnHidden>
      <Form
        layout="vertical"
        onValuesChange={guard.changed}
        initialValues={Object.fromEntries(profileFields.map((f) => [f, profileValue(user, f)]))}
        onFinish={(v: Record<ProfileField, string>) => void save(v)}
      >
        <div className="ba-form-grid">
          {profileFields.map((f) => (
            <Form.Item
              key={f}
              name={f}
              label={t(`users.field.${f}`)}
              normalize={f === 'usageLocation' ? countryCode : undefined}
              rules={
                f === 'displayName'
                  ? [{ required: true, whitespace: true, message: t('users.required') }]
                  : f === 'usageLocation'
                    ? [{ pattern: countryCodePattern, message: t('error.location_invalid') }]
                    : []
              }
            >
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
