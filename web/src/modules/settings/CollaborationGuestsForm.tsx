import { useState } from 'react';
import { App, Button, Checkbox, Form } from 'antd';
import { useTranslation } from 'react-i18next';
import { useSetBlueIdPolicy } from '../../api/products';
import { useKeptForm } from '../../components/KeptForm';
import { useFollowSaved } from '../../lib/savedValues';
import { useUnsaved } from '../../lib/unsavedForms';
import { useSaveFailed } from './useSaveFailed';

interface Policy {
  guestsMayAccess?: boolean;
}

/** Guests in collaboration groups for the whole organization (docs/11 M-131, contract 1.89): off, no group gives its guests access. */
export function CollaborationGuestsForm({ policy, canEdit }: { policy: Policy; canEdit: boolean }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const failed = useSaveFailed();
  const save = useSetBlueIdPolicy();
  const draft = useKeptForm<Policy>('policy:collaboration-groups');
  const [form] = Form.useForm<Policy>();
  useFollowSaved(form, policy);
  const [dirty, setDirty] = useState(canEdit && !!draft.kept);
  useUnsaved(dirty);
  return (
    <Form
      form={form}
      layout="vertical"
      disabled={!canEdit}
      initialValues={canEdit ? { ...policy, ...draft.kept } : policy}
      onValuesChange={() => setDirty(true)}
      onFinish={(v) => {
        if (v.guestsMayAccess === policy.guestsMayAccess) return setDirty(false);
        const values = { guestsMayAccess: v.guestsMayAccess };
        void save.mutateAsync({ kind: 'collaboration-groups', values }).then(
          () => {
            draft.done();
            setDirty(false);
            void message.success(t('settings.security.saved'));
          },
          (e: unknown) => failed(e, () => draft.keep(values), form),
        );
      }}
    >
      {canEdit && draft.notice}
      <Form.Item name="guestsMayAccess" valuePropName="checked" extra={t('settings.security.groupGuests.help')}>
        <Checkbox>{t('settings.security.groupGuests.allow')}</Checkbox>
      </Form.Item>
      {canEdit && (
        <Button type="primary" htmlType="submit" loading={save.isPending}>
          {t('common.save')}
        </Button>
      )}
    </Form>
  );
}
