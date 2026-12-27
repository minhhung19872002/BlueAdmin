import { useState } from 'react';
import { Alert, App, Button, Drawer, Form, Input, InputNumber, Select, Space, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { usePartnerAdmin, type Customer } from '../../api/partners';
import type { Source } from '../../api/users';
import { useWhen } from '../../app/when';
import { useKeptForm } from '../../components/KeptForm';
import { SourceState } from '../../components/SourceState';
import { UserPicker, type UserOption } from '../../components/UserPicker';
import { useSaveFailed } from './useSaveFailed';

interface Invite {
  name: string;
  roles: string[];
  days: number;
}

/** The partner's side: an invitation for a customer. Its link is shown once; only the customer's global admin can accept it. */
export function InviteCustomerDrawer({ roles, onClose }: { roles: Source<string[]>; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const { moment } = useWhen();
  const [form] = Form.useForm<Invite>();
  const admin = usePartnerAdmin();
  const failed = useSaveFailed();
  const { kept, keep, notice } = useKeptForm<Invite>('partner-invite');
  const [made, setMade] = useState<{ link: string; expiresAt: string }>();
  const save = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    try {
      setMade(await admin.invite.mutateAsync(v));
    } catch (e) {
      failed(e, () => keep(v), form);
    }
  };
  return (
    <Drawer
      open
      size={560}
      title={t('partners.invite')}
      onClose={onClose}
      footer={
        made ? (
          <Button onClick={onClose}>{t('common.close')}</Button>
        ) : (
          <Space>
            <Button type="primary" loading={admin.invite.isPending} disabled={!roles.ok} onClick={() => void save()}>
              {t('partners.makeLink')}
            </Button>
            <Button onClick={onClose}>{t('home.cancel')}</Button>
          </Space>
        )
      }
    >
      {made ? (
        <Space orientation="vertical" className="ba-full">
          <Alert type="success" showIcon role="status" title={t('partners.linkMade')} description={t('partners.linkHelp', { until: moment(made.expiresAt) })} />
          <Input.TextArea readOnly autoSize value={made.link} aria-label={t('partners.link')} />
          <Button type="primary" onClick={() => void navigator.clipboard.writeText(made.link).then(() => message.success(t('partners.copied')), failed)}>
            {t('partners.copyLink')}
          </Button>
        </Space>
      ) : !roles.ok ? (
        <SourceState result={roles} systemName={t('systems.ID')} />
      ) : (
        <>
          {notice}
          <Typography.Paragraph>{t('partners.inviteHelp')}</Typography.Paragraph>
          <Form<Invite> form={form} layout="vertical" initialValues={kept ?? { days: 365 }}>
            <Form.Item name="name" label={t('partners.col.name')} extra={t('partners.nameHelp')} rules={[{ required: true, whitespace: true, message: t('users.required') }]}>
              <Input maxLength={128} />
            </Form.Item>
            <Form.Item name="roles" label={t('partners.col.roles')} extra={t('partners.rolesHelp')} rules={[{ required: true, message: t('users.required') }]}>
              <Select mode="multiple" optionFilterProp="label" options={(roles.value ?? []).map((r) => ({ value: r, label: t(`roles.name.${r}`, { defaultValue: r }) }))} />
            </Form.Item>
            <Form.Item name="days" label={t('partners.durationDays')} extra={t('partners.durationHelp')} rules={[{ required: true, message: t('users.required') }]}>
              <InputNumber min={1} max={730} precision={0} />
            </Form.Item>
          </Form>
        </>
      )}
    </Drawer>
  );
}

interface Person extends UserOption {
  roles: string[];
}

/** Who of the partner works at a customer, each with some or all of the roles the customer accepted. Saved as a whole list. */
export function CustomerPeopleDrawer({ customer: chosen, customers, onClose }: { customer: Customer | undefined; customers: Customer[]; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const admin = usePartnerAdmin();
  const failed = useSaveFailed();
  const { kept, keep, notice } = useKeptForm<{ id: string; people: Person[] }>('partner-people');
  const customer = chosen ?? customers.find((c) => c.id === kept?.id);
  const [people, setPeople] = useState<Person[]>(
    () =>
      (kept && kept.id === customer?.id ? kept.people : undefined) ??
      (customer?.people ?? []).flatMap((p) => (p.userId ? [{ value: p.userId, label: `${p.displayName} (${p.userPrincipalName})`, roles: p.roles }] : [])),
  );
  if (!customer) return null;
  const save = async () => {
    try {
      await admin.people.mutateAsync({ id: customer.id, people: people.map((p) => ({ userId: p.value, roles: p.roles })) });
      void message.success(t('common.saved'));
      onClose();
    } catch (e) {
      failed(e, () => keep({ id: customer.id, people }));
    }
  };
  const incomplete = people.some((p) => p.roles.length === 0);
  return (
    <Drawer
      open
      size={560}
      title={t('partners.peopleOf', { name: customer.customerName })}
      onClose={onClose}
      footer={
        <Space>
          <Button type="primary" loading={admin.people.isPending} disabled={incomplete} onClick={() => void save()}>
            {t('common.save')}
          </Button>
          <Button onClick={onClose}>{t('home.cancel')}</Button>
        </Space>
      }
    >
      {notice}
      <Typography.Paragraph>{t('partners.peopleHelp')}</Typography.Paragraph>
      <Form layout="vertical">
        <Form.Item label={t('partners.addPerson')}>
          <UserPicker
            value={undefined}
            onChange={() => undefined}
            onChangeOptions={(o) => {
              const p = o[0];
              if (p && !people.some((x) => x.value === p.value)) setPeople([...people, { ...p, roles: customer.roles }]);
            }}
            label={t('partners.addPerson')}
          />
        </Form.Item>
        {people.map((p) => (
          <Form.Item key={p.value} label={p.label} validateStatus={p.roles.length ? undefined : 'error'} help={p.roles.length ? undefined : t('users.required')}>
            <Space.Compact block>
              <Select
                mode="multiple"
                className="ba-full"
                aria-label={t('partners.rolesOf', { name: p.label })}
                value={p.roles}
                onChange={(roles: string[]) => setPeople(people.map((x) => (x.value === p.value ? { ...x, roles } : x)))}
                options={customer.roles.map((r) => ({ value: r, label: t(`roles.name.${r}`, { defaultValue: r }) }))}
              />
              <Button danger aria-label={t('partners.removePerson', { name: p.label })} onClick={() => setPeople(people.filter((x) => x.value !== p.value))}>
                {t('users.panel.remove')}
              </Button>
            </Space.Compact>
          </Form.Item>
        ))}
        {people.length === 0 && <Typography.Text type="secondary">{t('partners.noPeople')}</Typography.Text>}
      </Form>
    </Drawer>
  );
}
