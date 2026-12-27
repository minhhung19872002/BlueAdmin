import { useState } from 'react';
import { Alert, App, Button, Checkbox, Form, Radio, Switch } from 'antd';
import { useTranslation } from 'react-i18next';
import { useSetBlueIdPolicy } from '../../api/products';
import { useKeptForm } from '../../components/KeptForm';
import { resetMethods as methods, resetPolicyChange, type ResetPolicy as Policy } from '../../lib/settingsForms';
import { useFollowSaved } from '../../lib/savedValues';
import { useUnsaved } from '../../lib/unsavedForms';
import { GroupIdsSelect } from './GroupIdsSelect';
import { useSaveFailed } from './useSaveFailed';

/** BlueID's self-service password reset policy (contract 1.25, B-20): who may reset their own password and how they prove it. */
export function SelfServiceResetForm({ policy, canEdit }: { policy: Policy; canEdit: boolean }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const failed = useSaveFailed();
  const save = useSetBlueIdPolicy();
  const draft = useKeptForm<Policy>('policy:self-service-reset');
  const initial = canEdit ? { ...policy, ...draft.kept } : policy;
  const [form] = Form.useForm<Policy>();
  useFollowSaved(form, policy);
  const [dirty, setDirty] = useState(canEdit && !!draft.kept);
  useUnsaved(dirty);
  const enabled = Form.useWatch('enabled', form) ?? initial.enabled;
  const appliesTo = Form.useWatch('appliesTo', form) ?? initial.appliesTo;
  const label = (key: string) => t(`settings.security.sspr.${key}`);
  return (
    <Form
      form={form}
      layout="vertical"
      disabled={!canEdit}
      initialValues={{ ...initial, emailMethods: methods.filter((m) => (initial.emailMethods ?? []).includes(m)) }}
      onValuesChange={() => setDirty(true)}
      onFinish={(v) => {
        const values = resetPolicyChange(policy, v);
        if (Object.keys(values).length === 0) return setDirty(false);
        void save.mutateAsync({ kind: 'self-service-reset', values }).then(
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
      <Form.Item name="enabled" label={label('enabled')} valuePropName="checked">
        <Switch aria-label={label('enabled')} />
      </Form.Item>
      {enabled && (
        <>
          <Form.Item name="appliesTo" label={label('appliesTo')}>
            <Radio.Group options={(['ALL', 'GROUPS'] as const).map((x) => ({ value: x, label: label(`appliesTo${x}`) }))} />
          </Form.Item>
          {appliesTo === 'GROUPS' && (
            <Form.Item name="groupIds" label={label('groups')} rules={[{ required: true, type: 'array', min: 1, max: 20, message: label('groupsRule') }]}>
              <GroupIdsSelect saved={initial.groupIds ?? []} label={label('groups')} />
            </Form.Item>
          )}
          <Form.Item name="emailMethods" label={label('emailMethods')} 
            // A validator, not "required": antd would put aria-required on the checkbox group, which its role does not allow.
            rules={[{ validator: (_, v?: string[]) => ((v ?? []).length > 0 ? Promise.resolve() : Promise.reject(new Error(label('emailMethodsRule')))) }]}
          >
            <Checkbox.Group options={methods.map((m) => ({ value: m, label: label(`method${m}`) }))} />
          </Form.Item>
          <Form.Item name="secondFactor" label={label('secondFactor')}>
            <Radio.Group options={(['IF_REGISTERED', 'REQUIRED'] as const).map((x) => ({ value: x, label: label(`secondFactor${x}`) }))} />
          </Form.Item>
        </>
      )}
      <Alert type="info" showIcon title={label('note')} />
      {canEdit && (
        <Button type="primary" htmlType="submit" loading={save.isPending}>
          {t('settings.security.save')}
        </Button>
      )}
    </Form>
  );
}
