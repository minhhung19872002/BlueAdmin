import { App, Button, Form, Input, List, Select, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { useSuggestions, useSupportActions, type SupportContact, type SupportRequest } from '../../api/service';
import { errorText } from '../../components/Gated';

// Own module so the Help & support panel (on every page) does not pull the whole, lazily loaded Support page into the main bundle.

const services = ['ID', 'MAIL', 'CHAT', 'DRIVE', 'OFFICE', 'SITE', 'ADMIN', 'OTHER'];

interface NewRequest {
  title: string;
  description: string;
  service: string;
  severity: string;
  contact: SupportContact;
}

/** The new support request form: on the Support page and in the Help & support panel of every page (A-006). */
export function NewRequestForm({ me, onChanged, onCreated }: { me: Me; onChanged: () => void; onCreated: (r: SupportRequest) => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const actions = useSupportActions(false);
  const [form] = Form.useForm<NewRequest>();
  const title = Form.useWatch('title', form) ?? '';
  const suggestions = useSuggestions(title);
  const submit = (v: NewRequest) =>
    actions.create.mutateAsync(v).then(
      (r) => {
        void message.success(t('support.created_number', { number: r.number }));
        onCreated(r);
      },
      (e: unknown) => void message.error(errorText(t, e)),
    );
  return (
      <Form<NewRequest>
        form={form}
        layout="vertical"
        initialValues={{ severity: 'C', service: 'MAIL', contact: { name: me.displayName ?? '', email: me.email ?? '', preferredLanguage: me.locale.startsWith('vi') ? 'vi' : 'en' } }}
        onValuesChange={onChanged}
        onFinish={(v) => void submit(v)}
      >
        <Form.Item name="title" label={t('support.col.title')} rules={[{ required: true, whitespace: true, message: t('users.required') }]}>
          <Input maxLength={200} />
        </Form.Item>
        {(suggestions.data ?? []).length > 0 && (
          <List
            size="small"
            bordered
            className="ba-gap"
            header={t('support.suggestions')}
            dataSource={suggestions.data}
            renderItem={(p) => (
              <List.Item>
                <Typography.Link href={`/messages/${p.id}`} target="_blank" rel="noopener noreferrer">
                  {p.title}
                </Typography.Link>
              </List.Item>
            )}
          />
        )}
        <Form.Item name="description" label={t('support.description')} rules={[{ required: true, whitespace: true, message: t('users.required') }]}>
          <Input.TextArea rows={6} maxLength={10000} />
        </Form.Item>
        <Form.Item name="service" label={t('support.service')}>
          <Select options={services.map((s) => ({ value: s, label: t(`systems.${s}`) }))} />
        </Form.Item>
        <Form.Item name="severity" label={t('support.severity')} extra={t('support.severityHelp')}>
          <Select options={['A', 'B', 'C'].map((s) => ({ value: s, label: t(`support.severities.${s}`) }))} />
        </Form.Item>
        <Form.Item name={['contact', 'name']} label={t('billing.contactName')} rules={[{ required: true, whitespace: true, message: t('users.required') }]}>
          <Input maxLength={200} />
        </Form.Item>
        <Form.Item name={['contact', 'email']} label={t('billing.contactEmail')} rules={[{ required: true, type: 'email', message: t('error.contact_email_invalid') }]}>
          <Input maxLength={320} />
        </Form.Item>
        <Form.Item name={['contact', 'phone']} label={t('billing.contactPhone')}>
          <Input maxLength={40} />
        </Form.Item>
        <Form.Item name={['contact', 'preferredLanguage']} label={t('support.language')}>
          <Select options={['en', 'vi'].map((l) => ({ value: l, label: t(`region.name.${l}`) }))} />
        </Form.Item>
        <Typography.Paragraph type="secondary">{t('support.attachLater')}</Typography.Paragraph>
        <Button type="primary" htmlType="submit" loading={actions.create.isPending}>
          {t('support.submit')}
        </Button>
      </Form>
  );
}
