import { useState } from 'react';
import { Alert, App, Button, Checkbox, Form, Radio, Select, Switch } from 'antd';
import { useTranslation } from 'react-i18next';
import { useSetBlueIdPolicy } from '../../api/products';
import { useGroups } from '../../api/groups';
import { errorText } from '../../components/Gated';

const methods = ['ALTERNATE_EMAIL', 'PRIMARY_EMAIL'] as const;

interface Policy {
  enabled?: boolean;
  appliesTo?: 'ALL' | 'GROUPS';
  groupIds?: string[];
  emailMethods?: string[];
  secondFactor?: 'IF_REGISTERED' | 'REQUIRED';
}

/** BlueID's self-service password reset policy (contract 1.25, B-20): who may reset their own password and how they prove it. */
export function SelfServiceResetForm({ policy, canEdit }: { policy: Policy; canEdit: boolean }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const save = useSetBlueIdPolicy();
  const [form] = Form.useForm<Policy>();
  const enabled = Form.useWatch('enabled', form) ?? policy.enabled;
  const appliesTo = Form.useWatch('appliesTo', form) ?? policy.appliesTo;
  const [search, setSearch] = useState('');
  const groups = useGroups('', search, null);
  const [known, setKnown] = useState<Record<string, string>>({});
  const found = groups.data?.groups.value ?? [];
  const options = [
    ...found.map((g) => ({ value: g.id, label: g.displayName })),
    ...(policy.groupIds ?? []).filter((id) => !found.some((g) => g.id === id)).map((id) => ({ value: id, label: known[id] ?? id })),
  ];
  const label = (key: string) => t(`settings.security.sspr.${key}`);
  return (
    <Form
      form={form}
      layout="vertical"
      disabled={!canEdit}
      initialValues={{ ...policy, emailMethods: methods.filter((m) => (policy.emailMethods ?? []).includes(m)) }}
      onFinish={(v) => {
        // Methods are tried in this order (contract 1.25): the alternate address, then the primary one.
        const next: Policy = { ...v, emailMethods: methods.filter((m) => (v.emailMethods ?? []).includes(m)), groupIds: v.appliesTo === 'GROUPS' ? (v.groupIds ?? []) : [] };
        const values = Object.fromEntries(
          Object.entries(next).filter(([k, x]) => JSON.stringify(x) !== JSON.stringify(policy[k as keyof Policy])),
        );
        if (Object.keys(values).length === 0) return;
        void save.mutateAsync({ kind: 'self-service-reset', values }).then(
          () => void message.success(t('settings.security.saved')),
          (e: unknown) => void message.error(errorText(t, e)),
        );
      }}
    >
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
              <Select
                mode="multiple"
                showSearch
                aria-label={label('groups')}
                filterOption={false}
                onSearch={setSearch}
                onChange={(ids: string[]) => setKnown((k) => ({ ...k, ...Object.fromEntries(found.filter((g) => ids.includes(g.id)).map((g) => [g.id, g.displayName])) }))}
                loading={groups.isFetching}
                options={options}
              />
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
