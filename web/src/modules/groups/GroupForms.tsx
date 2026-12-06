import { App, Button, Drawer, Form, Input, Modal, Radio, Select, Space } from 'antd';
import { useTranslation } from 'react-i18next';
import { useGroupAdmin, type Group, type GroupChanges, type NewGroupBody } from '../../api/groups';
import { useDomains } from '../../api/users';
import { SourceState } from '../../components/SourceState';
import { errorText } from '../../components/Gated';

const kinds = ['SECURITY', 'MAIL_SECURITY', 'DISTRIBUTION'];

/** Add a group (spec 6.3): BlueID POST /admin/v1/groups (contract 1.23, B-14). Mail-enabled kinds get an address on a verified domain. */
export function CreateGroupDrawer({ onClose, onCreated }: { onClose: () => void; onCreated: (g: Group) => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const [form] = Form.useForm<NewGroupBody>();
  const admin = useGroupAdmin();
  const domains = useDomains();
  const verified = (domains.data?.value ?? []).filter((d) => d.verified);
  const type = Form.useWatch('type', form);
  const membership = Form.useWatch('membership', form);

  const submit = async (v: NewGroupBody) => {
    try {
      const g = await admin.create.mutateAsync({
        ...v,
        domain: v.type === 'SECURITY' ? undefined : (v.domain ?? verified.find((d) => d.isDefault)?.name),
        mailLocalPart: v.type === 'SECURITY' ? undefined : v.mailLocalPart,
        dynamicRule: v.membership === 'DYNAMIC' ? v.dynamicRule : undefined,
      });
      void message.success(t('groups.created', { name: g.displayName }));
      onCreated(g);
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  return (
    <Drawer open width={560} onClose={onClose} title={t('groups.add')}>
      {domains.data && !domains.data.ok && <SourceState result={domains.data} systemName={t('systems.ID')} onRetry={() => void domains.refetch()} />}
      <Form form={form} layout="vertical" initialValues={{ type: 'SECURITY', membership: 'ASSIGNED', visibility: 'PUBLIC' }} onFinish={(v) => void submit(v)}>
        <Form.Item name="type" label={t('groups.col.type')}>
          <Radio.Group options={kinds.map((k) => ({ value: k, label: t(`groups.type.${k}`) }))} />
        </Form.Item>
        <Form.Item name="displayName" label={t('groups.col.name')} rules={[{ required: true, message: t('users.required') }]}>
          <Input maxLength={256} />
        </Form.Item>
        <Form.Item name="description" label={t('groups.field.description')}>
          <Input.TextArea maxLength={1024} rows={2} />
        </Form.Item>
        {type !== 'SECURITY' && (
          <Form.Item label={t('groups.col.mail')} required>
            <Space.Compact block>
              <Form.Item name="mailLocalPart" noStyle rules={[{ required: true, message: t('users.required') }, { pattern: /^[A-Za-z0-9_-][A-Za-z0-9._-]*$/, message: t('error.mail_invalid') }]}>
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
        <Form.Item name="membership" label={t('groups.field.membership')}>
          <Radio.Group options={['ASSIGNED', 'DYNAMIC'].map((k) => ({ value: k, label: t(`groups.membership.${k}`) }))} />
        </Form.Item>
        {membership === 'DYNAMIC' && (
          <Form.Item name="dynamicRule" label={t('groups.field.dynamicRule')} extra={t('groups.field.dynamicRuleHelp')} rules={[{ required: true, message: t('users.required') }]}>
            <Input.TextArea maxLength={2048} rows={3} />
          </Form.Item>
        )}
        <Form.Item name="visibility" label={t('groups.col.visibility')}>
          <Radio.Group options={['PUBLIC', 'PRIVATE'].map((k) => ({ value: k, label: t(`groups.visibility.${k}`) }))} />
        </Form.Item>
        <Button type="primary" htmlType="submit" loading={admin.create.isPending}>
          {t('groups.add')}
        </Button>
      </Form>
    </Drawer>
  );
}

/** Edit a group's name, description, privacy and rule (PATCH /admin/v1/groups/{id}); only changed fields are sent. */
export function EditGroupModal({ group, onClose }: { group: Group; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const [form] = Form.useForm<GroupChanges>();
  const admin = useGroupAdmin();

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
        initialValues={{ displayName: group.displayName, description: group.description ?? '', visibility: group.visibility ?? 'PUBLIC', dynamicRule: group.dynamicRule ?? '' }}
        onFinish={(v) => void submit(v)}
      >
        <Form.Item name="displayName" label={t('groups.col.name')} rules={[{ required: true, message: t('users.required') }]}>
          <Input maxLength={256} />
        </Form.Item>
        <Form.Item name="description" label={t('groups.field.description')}>
          <Input.TextArea maxLength={1024} rows={2} />
        </Form.Item>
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
