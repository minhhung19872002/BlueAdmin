import { useState } from 'react';
import { Alert, App, Button, Descriptions, Drawer, Form, Input, Modal, Radio, Select, Space, Steps } from 'antd';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { useGroupAdmin, useGroupMembers, type Group, type GroupChanges, type NewGroupBody } from '../../api/groups';
import { useDomains } from '../../api/users';
import { SourceState } from '../../components/SourceState';
import { errorText } from '../../components/Gated';
import { UserPicker, type UserOption } from '../../components/UserPicker';

const kinds = ['SECURITY', 'MAIL_SECURITY', 'DISTRIBUTION'];

/** The part of a group's address before the @, as the server checks it. */
const mailNameRules = (t: TFunction) => [
  { required: true, message: t('users.required') },
  { pattern: /^[A-Za-z0-9_-][A-Za-z0-9._-]*$/, message: t('error.mail_invalid') },
];

/** Add a group (spec 6.3) in the steps of the Microsoft 365 admin center (docs/11 M-109): Basics → Owners → Members → Settings → Review.
 * BlueID creates the group (POST /admin/v1/groups, contract 1.23, B-14); owners and members are then added one by one through the
 * same audited calls as the group's panel. Mail-enabled kinds get an address on a verified domain. */
export function CreateGroupDrawer({ onClose, onCreated }: { onClose: () => void; onCreated: (g: Group) => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const [form] = Form.useForm<NewGroupBody>();
  const admin = useGroupAdmin();
  const members = useGroupMembers();
  const domains = useDomains();
  const verified = (domains.data?.value ?? []).filter((d) => d.verified);
  const type = Form.useWatch('type', { form, preserve: true });
  const membership = Form.useWatch('membership', { form, preserve: true });
  const [step, setStep] = useState(0);
  const [owners, setOwners] = useState<UserOption[]>([]);
  const [people, setPeople] = useState<UserOption[]>([]);
  const [busy, setBusy] = useState(false);
  const dynamic = membership === 'DYNAMIC';
  const steps = ['basics', 'owners', 'members', 'settings', 'review'];
  // Fields checked before leaving each step.
  const fieldsOf: Record<number, (keyof NewGroupBody)[]> = {
    0: ['type', 'displayName', 'description', 'membership', 'dynamicRule'],
    3: ['mailLocalPart', 'domain', 'visibility'],
  };

  const next = async () => {
    try {
      await form.validateFields(fieldsOf[step] ?? []);
      setStep(step + 1);
    } catch {
      // The form shows what is missing.
    }
  };

  const create = async () => {
    const v = form.getFieldsValue(true) as NewGroupBody;
    setBusy(true);
    try {
      const g = await admin.create.mutateAsync({
        ...v,
        domain: v.type === 'SECURITY' ? undefined : (v.domain ?? verified.find((d) => d.isDefault)?.name),
        mailLocalPart: v.type === 'SECURITY' ? undefined : v.mailLocalPart,
        dynamicRule: v.membership === 'DYNAMIC' ? v.dynamicRule : undefined,
      });
      let failed = 0;
      for (const o of owners) {
        try {
          await admin.addOwner.mutateAsync({ id: g.id, userId: o.value });
        } catch {
          failed++;
        }
      }
      for (const p of dynamic ? [] : people) {
        try {
          await members.add.mutateAsync({ groupId: g.id, type: 'user', id: p.value });
        } catch {
          failed++;
        }
      }
      if (failed > 0) void message.warning(t('groups.wizard.partly', { name: g.displayName, count: failed }));
      else void message.success(t('groups.created', { name: g.displayName }));
      onCreated(g);
    } catch (e) {
      void message.error(errorText(t, e));
    } finally {
      setBusy(false);
    }
  };

  const v = form.getFieldsValue(true) as NewGroupBody;
  const mail = v.type && v.type !== 'SECURITY' && v.mailLocalPart ? `${v.mailLocalPart}@${v.domain ?? verified.find((d) => d.isDefault)?.name ?? ''}` : null;

  return (
    <Drawer open size={640} onClose={onClose} title={t('groups.add')}>
      <Steps size="small" current={step} className="ba-steps" items={steps.map((k) => ({ title: t(`groups.wizard.step.${k}`) }))} />
      {domains.data && !domains.data.ok && <SourceState result={domains.data} systemName={t('systems.ID')} onRetry={() => void domains.refetch()} />}
      <Form form={form} layout="vertical" preserve initialValues={{ type: 'SECURITY', membership: 'ASSIGNED', visibility: 'PUBLIC' }}>
        {step === 0 && (
          <>
            <Form.Item name="type" label={t('groups.col.type')}>
              <Radio.Group options={kinds.map((k) => ({ value: k, label: t(`groups.type.${k}`) }))} />
            </Form.Item>
            <Form.Item name="displayName" label={t('groups.col.name')} rules={[{ required: true, message: t('users.required') }]}>
              <Input maxLength={256} />
            </Form.Item>
            <Form.Item name="description" label={t('groups.field.description')}>
              <Input.TextArea maxLength={1024} rows={2} />
            </Form.Item>
            <Form.Item name="membership" label={t('groups.field.membership')}>
              <Radio.Group options={['ASSIGNED', 'DYNAMIC'].map((k) => ({ value: k, label: t(`groups.membership.${k}`) }))} />
            </Form.Item>
            {dynamic && (
              <Form.Item name="dynamicRule" label={t('groups.field.dynamicRule')} extra={t('groups.field.dynamicRuleHelp')} rules={[{ required: true, message: t('users.required') }]}>
                <Input.TextArea maxLength={2048} rows={3} />
              </Form.Item>
            )}
          </>
        )}
        {step === 1 && (
          <Form.Item label={t('groups.wizard.owners')} extra={t('groups.wizard.ownersHelp')}>
            <UserPicker
              multiple
              label={t('groups.wizard.owners')}
              value={owners.map((o) => o.value)}
              labels={owners}
              onChange={() => undefined}
              onChangeOptions={setOwners}
            />
          </Form.Item>
        )}
        {step === 2 &&
          (dynamic ? (
            <Alert type="info" showIcon title={t('groups.wizard.dynamicMembers')} />
          ) : (
            <Form.Item label={t('groups.wizard.members')} extra={t('groups.wizard.membersHelp')}>
              <UserPicker
                multiple
                label={t('groups.wizard.members')}
                value={people.map((o) => o.value)}
                labels={people}
                onChange={() => undefined}
                onChangeOptions={setPeople}
              />
            </Form.Item>
          ))}
        {step === 3 && (
          <>
            {type !== 'SECURITY' && (
              <Form.Item label={t('groups.col.mail')} required>
                <Space.Compact block>
                  <Form.Item name="mailLocalPart" noStyle rules={mailNameRules(t)}>
                    <Input maxLength={64} aria-label={t('groups.col.mail')} />
                  </Form.Item>
                  <Form.Item name="domain" noStyle>
                    <Select
                      className="ba-domain-select"
                      aria-label={t('groups.field.domain')}
                      placeholder={verified.find((d) => d.isDefault)?.name}
                      options={verified.map((d) => ({ value: d.name, label: '@' + (d.unicodeName ?? d.name) }))}
                    />
                  </Form.Item>
                </Space.Compact>
              </Form.Item>
            )}
            <Form.Item name="visibility" label={t('groups.col.visibility')}>
              <Radio.Group options={['PUBLIC', 'PRIVATE'].map((k) => ({ value: k, label: t(`groups.visibility.${k}`) }))} />
            </Form.Item>
          </>
        )}
      </Form>
      {step === 4 && (
        <Descriptions column={1} size="small" bordered className="ba-gap">
          <Descriptions.Item label={t('groups.col.type')}>{t(`groups.type.${v.type}`)}</Descriptions.Item>
          <Descriptions.Item label={t('groups.col.name')}>{v.displayName}</Descriptions.Item>
          {v.description && <Descriptions.Item label={t('groups.field.description')}>{v.description}</Descriptions.Item>}
          <Descriptions.Item label={t('groups.field.membership')}>{t(`groups.membership.${v.membership}`)}</Descriptions.Item>
          {dynamic && <Descriptions.Item label={t('groups.field.dynamicRule')}>{v.dynamicRule}</Descriptions.Item>}
          <Descriptions.Item label={t('groups.wizard.owners')}>{owners.length > 0 ? owners.map((o) => o.label).join(', ') : t('groups.wizard.none')}</Descriptions.Item>
          {!dynamic && (
            <Descriptions.Item label={t('groups.wizard.members')}>{people.length > 0 ? people.map((o) => o.label).join(', ') : t('groups.wizard.none')}</Descriptions.Item>
          )}
          {mail && <Descriptions.Item label={t('groups.col.mail')}>{mail}</Descriptions.Item>}
          <Descriptions.Item label={t('groups.col.visibility')}>{t(`groups.visibility.${v.visibility}`)}</Descriptions.Item>
        </Descriptions>
      )}
      <Space className="ba-gap">
        {step > 0 && <Button onClick={() => setStep(step - 1)}>{t('common.back')}</Button>}
        {step < 4 ? (
          <Button type="primary" onClick={() => void next()}>
            {t('common.next')}
          </Button>
        ) : (
          <Button type="primary" loading={busy} onClick={() => void create()}>
            {t('groups.wizard.create')}
          </Button>
        )}
      </Space>
    </Drawer>
  );
}

/** Edit a group's name, description, privacy and rule (PATCH /admin/v1/groups/{id}); only changed fields are sent. */
export function EditGroupModal({ group, onClose }: { group: Group; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const [form] = Form.useForm<GroupChanges>();
  const admin = useGroupAdmin();
  const domains = useDomains();
  const verified = domains.data?.ok ? (domains.data.value ?? []) : [];
  const hasMail = group.type !== 'SECURITY';
  const at = group.mail?.lastIndexOf('@') ?? -1;

  const submit = async (v: GroupChanges) => {
    try {
      await admin.update.mutateAsync({ id: group.id, changes: v });
      onClose();
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  return (
    <Modal open title={t('groups.edit')} okText={t('common.save')} cancelText={t('home.cancel')} confirmLoading={admin.update.isPending} onOk={() => form.submit()} onCancel={onClose}>
      <Form
        form={form}
        layout="vertical"
        initialValues={{ displayName: group.displayName, description: group.description ?? '', visibility: group.visibility ?? 'PUBLIC', dynamicRule: group.dynamicRule ?? '', ...(group.mail ? { mailLocalPart: group.mail.slice(0, at), domain: group.mail.slice(at + 1) } : {}) }}
        onFinish={(v) => void submit(v)}
      >
        <Form.Item name="displayName" label={t('groups.col.name')} rules={[{ required: true, message: t('users.required') }]}>
          <Input maxLength={256} />
        </Form.Item>
        <Form.Item name="description" label={t('groups.field.description')}>
          <Input.TextArea maxLength={1024} rows={2} />
        </Form.Item>
        {hasMail && (
          <Form.Item label={t('groups.col.mail')} required extra={t('groups.mailHelp')}>
            <Space.Compact block>
              <Form.Item name="mailLocalPart" noStyle rules={mailNameRules(t)}>
                <Input maxLength={64} aria-label={t('groups.col.mail')} />
              </Form.Item>
              <Form.Item name="domain" noStyle rules={[{ required: true, message: t('users.required') }]}>
                <Select
                  aria-label={t('groups.field.domain')}
                  className="ba-domain-select"
                  loading={domains.isPending}
                  options={verified.map((d) => ({ value: d.name, label: `@${d.unicodeName ?? d.name}` }))}
                />
              </Form.Item>
            </Space.Compact>
          </Form.Item>
        )}
        <Form.Item name="visibility" label={t('groups.col.visibility')}>
          <Radio.Group options={['PUBLIC', 'PRIVATE'].map((k) => ({ value: k, label: t(`groups.visibility.${k}`) }))} />
        </Form.Item>
        {group.membership === 'DYNAMIC' && (
          <Form.Item name="dynamicRule" label={t('groups.field.dynamicRule')} rules={[{ required: true, message: t('users.required') }]}>
            <Input.TextArea maxLength={2048} rows={3} />
          </Form.Item>
        )}
      </Form>
    </Modal>
  );
}
