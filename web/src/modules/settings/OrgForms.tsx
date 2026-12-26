import { useMemo, useState } from 'react';
import { App, Button, ColorPicker, Form, Input, Modal, Select, Space, Switch, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { timeZoneOptions } from '../../lib/timeZones';
import { supportedLocales } from '../../i18n';
import { useOrgAdmin, type Branding, type TenantSettings } from '../../api/products';
import { errorText } from '../../components/Gated';
import { ImageRow } from './ImageRow';
import { readableWithWhite } from '../../lib/contrast';
import { showRefused } from '../../lib/refusedField';
import { changedValues, useFollowSaved } from '../../lib/savedValues';
import { pickedColor } from '../../lib/settingsForms';
import { useUnsaved } from '../../lib/unsavedForms';
import { useDiscardGuard } from '../../lib/useDiscardGuard';


/** Name, defaults, address and technical contact — BlueID's tenant (PATCH /admin/v1/tenant, contract 1.23). */
export function EditOrgModal({ settings, onClose }: { settings: TenantSettings; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const org = useOrgAdmin();
  const zones = useMemo(() => timeZoneOptions(settings.defaultTimeZone), [settings.defaultTimeZone]);
  const [form] = Form.useForm<TenantSettings>();
  useFollowSaved(form, settings);
  const guard = useDiscardGuard(onClose);
  const field = (key: string, max: number) => (
    <Form.Item name={['profile', key]} label={t(`settings.profile.field.${key}`)}>
      <Input maxLength={max} />
    </Form.Item>
  );
  return (
    <Modal open width={640} title={t('settings.profile.editOrganization')} okText={t('common.save')} cancelText={t('home.cancel')} confirmLoading={org.organization.isPending} onOk={() => form.submit()} onCancel={guard.close}>
      <Form
        form={form}
        name="organization"
        layout="vertical"
        initialValues={{ ...settings, profile: settings.profile ?? {} }}
        onValuesChange={guard.changed}
        onFinish={(v) => {
          // Only what changed: another admin may have changed the rest meanwhile.
          const changes = changedValues(v, settings);
          if (Object.keys(changes).length === 0) return guard.done();
          void org.organization.mutateAsync(changes).then(
            () => {
              void message.success(t('common.saved'));
              guard.done();
            },
            (e: unknown) => {
              if (!showRefused(form, t, e)) void message.error(errorText(t, e));
            },
          );
        }}
      >
        <Form.Item name="name" label={t('settings.profile.name')} rules={[{ required: true, whitespace: true, message: t('users.required') }]}>
          <Input maxLength={128} />
        </Form.Item>
        <Space wrap>
          <Form.Item name="defaultLocale" label={t('settings.profile.locale')}>
            <Select className="ba-domain-select" options={supportedLocales.map((l) => ({ value: l, label: t(`settings.profile.localeName.${l}`) }))} />
          </Form.Item>
          <Form.Item name="defaultTimeZone" label={t('settings.profile.timeZone')}>
            <Select className="ba-domain-select" showSearch={{ optionFilterProp: 'label' }} options={zones} />
          </Form.Item>
        </Space>
        {field('street', 200)}
        <Space wrap>
          {field('city', 100)}
          {field('region', 100)}
          {field('postalCode', 20)}
          {field('country', 2)}
        </Space>
        {field('phone', 32)}
        <Typography.Title level={2} className="ba-h3">
          {t('settings.profile.technicalContact')}
        </Typography.Title>
        <Space wrap>
          {field('technicalContactName', 128)}
          <Form.Item name={['profile', 'technicalContactEmail']} label={t('settings.profile.field.technicalContactEmail')} rules={[{ type: 'email', message: t('error.email_invalid') }]}>
            <Input maxLength={254} />
          </Form.Item>
        </Space>
        <Typography.Title level={2} className="ba-h3">
          {t('settings.profile.helpdesk')}
        </Typography.Title>
        <Typography.Paragraph type="secondary">{t('settings.profile.helpdeskHelp')}</Typography.Paragraph>
        <Form.Item name={['profile', 'helpdesk', 'title']} label={t('settings.profile.field.helpdeskTitle')}>
          <Input maxLength={100} />
        </Form.Item>
        <Space wrap>
          <Form.Item name={['profile', 'helpdesk', 'phone']} label={t('settings.profile.field.helpdeskPhone')}>
            <Input maxLength={32} inputMode="tel" />
          </Form.Item>
          <Form.Item name={['profile', 'helpdesk', 'email']} label={t('settings.profile.field.helpdeskEmail')} rules={[{ type: 'email', message: t('error.email_invalid') }]}>
            <Input maxLength={254} />
          </Form.Item>
        </Space>
        <Form.Item name={['profile', 'helpdesk', 'url']} label={t('settings.profile.field.helpdeskUrl')} rules={[{ pattern: /^https:\/\//, message: t('settings.profile.httpsRule') }]}>
          <Input inputMode="url" />
        </Form.Item>
        <Form.Item name="usersMayConsent" label={t('settings.profile.usersMayConsent')} valuePropName="checked">
          <Switch aria-label={t('settings.profile.usersMayConsent')} />
        </Form.Item>
      </Form>
    </Modal>
  );
}

/** What people see on BlueID's sign-in page (PUT /admin/v1/branding, logo and background). */
export function BrandingForm({ branding, canEdit }: { branding: Branding; canEdit: boolean }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const org = useOrgAdmin();
  const [form] = Form.useForm<Branding>();
  useFollowSaved(form, branding);
  const [dirty, setDirty] = useState(false);
  useUnsaved(dirty);
  const image = (kind: 'logo' | 'logo-dark' | 'background', has: boolean, accept: string) => (
    <ImageRow name={t(`settings.profile.${kind}`)} has={has} accept={accept} canEdit={canEdit} save={(image) => org.image.mutateAsync({ kind, image })} />
  );
  return (
    <Space orientation="vertical" className="ba-full">
      <Form
        form={form}
        name="branding"
        layout="vertical"
        disabled={!canEdit}
        initialValues={branding}
        onValuesChange={() => setDirty(true)}
        onFinish={(v) =>
          void org.branding.mutateAsync(v).then(
            () => {
              setDirty(false);
              void message.success(t('common.saved'));
            },
            (e: unknown) => {
              if (!showRefused(form, t, e)) void message.error(errorText(t, e));
            },
          )
        }
      >
        <Form.Item name="displayName" label={t('settings.profile.field.displayName')}>
          <Input maxLength={128} />
        </Form.Item>
        <Form.Item
          name="accentColor"
          label={t('settings.profile.field.accentColor')}
          rules={[{ validator: (_, v?: string | null) => (!v || readableWithWhite(v) ? Promise.resolve() : Promise.reject(new Error(t('error.branding_color_contrast')))) }]}
          getValueFromEvent={pickedColor}
        >
          <ColorPicker format="hex" showText allowClear disabledAlpha aria-label={t('settings.profile.field.accentColor')} />
        </Form.Item>
        <Form.Item name="signInMessage" label={t('settings.profile.field.signInMessage')}>
          <Input.TextArea maxLength={500} rows={2} />
        </Form.Item>
        <Space wrap className="ba-full">
          <Form.Item name="termsUrl" label={t('settings.profile.field.termsUrl')} rules={[{ pattern: /^https:\/\//, message: t('settings.profile.httpsRule') }]}>
            <Input type="url" maxLength={2048} />
          </Form.Item>
          <Form.Item name="privacyUrl" label={t('settings.profile.field.privacyUrl')} rules={[{ pattern: /^https:\/\//, message: t('settings.profile.httpsRule') }]}>
            <Input type="url" maxLength={2048} />
          </Form.Item>
        </Space>
        {canEdit && (
          <Button type="primary" htmlType="submit" loading={org.branding.isPending}>
            {t('common.save')}
          </Button>
        )}
      </Form>
      {image('logo', branding.hasLogo, 'image/png')}
      {typeof branding.hasDarkLogo === 'boolean' && image('logo-dark', branding.hasDarkLogo, 'image/png')}
      {image('background', branding.hasBackground, 'image/png,image/jpeg')}
    </Space>
  );
}
