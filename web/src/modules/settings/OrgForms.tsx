import { App, Button, ColorPicker, Form, Input, Modal, Select, Space, Switch, Typography, Upload } from 'antd';
import { DeleteOutlined, UploadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { supportedLocales } from '../../i18n';
import { useOrgAdmin, type Branding, type TenantSettings } from '../../api/products';
import { errorText } from '../../components/Gated';

const timeZones = (): string[] => (Intl as unknown as { supportedValuesOf?: (k: string) => string[] }).supportedValuesOf?.('timeZone') ?? [];

/** Name, defaults, address and technical contact — BlueID's tenant (PATCH /admin/v1/tenant, contract 1.23). */
export function EditOrgModal({ settings, onClose }: { settings: TenantSettings; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const org = useOrgAdmin();
  const [form] = Form.useForm<TenantSettings>();
  const field = (key: string, max: number) => (
    <Form.Item name={['profile', key]} label={t(`settings.profile.field.${key}`)}>
      <Input maxLength={max} />
    </Form.Item>
  );
  return (
    <Modal open width={640} title={t('settings.profile.editOrganization')} okText={t('common.save')} cancelText={t('home.cancel')} confirmLoading={org.organization.isPending} onOk={() => form.submit()} onCancel={onClose}>
      <Form
        form={form}
        name="organization"
        layout="vertical"
        initialValues={{ ...settings, profile: settings.profile ?? {} }}
        onFinish={(v) =>
          void org.organization.mutateAsync(v).then(
            () => {
              void message.success(t('common.saved'));
              onClose();
            },
            (e: unknown) => void message.error(errorText(t, e)),
          )
        }
      >
        <Form.Item name="name" label={t('settings.profile.name')} rules={[{ required: true, message: t('users.required') }]}>
          <Input maxLength={128} />
        </Form.Item>
        <Space wrap>
          <Form.Item name="defaultLocale" label={t('settings.profile.locale')}>
            <Select className="ba-domain-select" options={supportedLocales.map((l) => ({ value: l, label: t(`settings.profile.localeName.${l}`) }))} />
          </Form.Item>
          <Form.Item name="defaultTimeZone" label={t('settings.profile.timeZone')}>
            <Select className="ba-domain-select" showSearch options={timeZones().map((z) => ({ value: z, label: z }))} />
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

const readBase64 = (file: File) =>
  new Promise<string>((resolve, reject) => {
    const r = new FileReader();
    r.onload = () => resolve(String(r.result).replace(/^data:[^,]*,/, ''));
    r.onerror = () => reject(r.error ?? new Error('read'));
    r.readAsDataURL(file);
  });

/** What people see on BlueID's sign-in page (PUT /admin/v1/branding, logo and background). */
export function BrandingForm({ branding, canEdit }: { branding: Branding; canEdit: boolean }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const org = useOrgAdmin();
  const [form] = Form.useForm<Branding>();
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const image = (kind: 'logo' | 'background', has: boolean, accept: string) => (
    <Space>
      <Typography.Text>{t(`settings.profile.${kind}`)}</Typography.Text>
      <Typography.Text type="secondary">{t(has ? 'settings.profile.imageSet' : 'settings.profile.imageNone')}</Typography.Text>
      {canEdit && (
        <>
          <Upload
            accept={accept}
            showUploadList={false}
            beforeUpload={(file) => {
              void readBase64(file)
                .then((b64) => org.image.mutateAsync({ kind, image: b64 }))
                .then(() => void message.success(t('common.saved')), fail);
              return false;
            }}
          >
            <Button icon={<UploadOutlined />}>{t('settings.profile.upload', { name: t(`settings.profile.${kind}`) })}</Button>
          </Upload>
          {has && (
            <Button
              icon={<DeleteOutlined />}
              aria-label={t('settings.profile.removeImage', { name: t(`settings.profile.${kind}`) })}
              onClick={() => void org.image.mutateAsync({ kind, image: null }).catch(fail)}
            />
          )}
        </>
      )}
    </Space>
  );
  return (
    <Space orientation="vertical" className="ba-full">
      <Form
        form={form}
        name="branding"
        layout="vertical"
        disabled={!canEdit}
        initialValues={branding}
        onFinish={(v) => void org.branding.mutateAsync(v).then(() => void message.success(t('common.saved')), fail)}
      >
        <Form.Item name="displayName" label={t('settings.profile.field.displayName')}>
          <Input maxLength={128} />
        </Form.Item>
        <Form.Item
          name="accentColor"
          label={t('settings.profile.field.accentColor')}
          getValueFromEvent={(c: { toHexString: () => string } | null) => c?.toHexString() ?? null}
        >
          <ColorPicker format="hex" showText allowClear disabledAlpha aria-label={t('settings.profile.field.accentColor')} />
        </Form.Item>
        <Form.Item name="signInMessage" label={t('settings.profile.field.signInMessage')}>
          <Input.TextArea maxLength={500} rows={2} />
        </Form.Item>
        <Space wrap>
          <Form.Item name="termsUrl" label={t('settings.profile.field.termsUrl')}>
            <Input type="url" maxLength={2048} />
          </Form.Item>
          <Form.Item name="privacyUrl" label={t('settings.profile.field.privacyUrl')}>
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
      {image('background', branding.hasBackground, 'image/png,image/jpeg')}
    </Space>
  );
}
