import { App, Button, Card, Form, InputNumber, Space, Spin, Switch, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { usePatchSettings, useSecuritySettings, useSetBlueIdPolicy, type ProductSettings } from '../../api/products';
import { errorText } from '../../components/Gated';
import { DescriptorForm } from '../../components/DescriptorForm';
import { SourceState } from '../../components/SourceState';
import { SelfServiceResetForm } from './SelfServiceResetForm';
import { ErrorView } from '../../components/Pages';
import { IdleTimeoutCard } from './IdleTimeoutCard';
import { GuestInvitationsForm } from './GuestInvitationsForm';
import { ProfileFieldsForm } from './ProfileFieldsForm';

/** Security and privacy (spec 6.7): BlueID policies plus every product's settings tagged "security" (contract 9). */
export function SecurityPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const security = useSecuritySettings();
  if (security.isPending) return <Spin />;
  if (security.isError) return <ErrorView error={security.error} onRetry={() => void security.refetch()} />;
  const d = security.data;
  const blueId = [
    ['passwordPolicy', 'password', d.passwordPolicy],
    ['defaultMfa', 'mfa', d.defaultMfa],
    ['tokenPolicy', 'tokens', d.tokenPolicy],
  ] as const;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.settings.security')}
      </Typography.Title>
      <Space orientation="vertical" className="ba-full" size="large">
        <Card title={t('systems.ID')}>
          <Space orientation="vertical" className="ba-full">
            {blueId.map(([key, kind, source]) => (
              <div key={key} className="ba-vertical">
                <Typography.Title level={2} className="ba-h3">
                  {t(`settings.security.${key}`)}
                </Typography.Title>
                {source.ok && source.value ? (
                  <PolicyForm kind={kind} policy={source.value} canEdit={d.canEdit} />
                ) : (
                  <SourceState result={source} systemName={t('systems.ID')} onRetry={() => void security.refetch()} />
                )}
              </div>
            ))}
            <div className="ba-vertical">
              <Typography.Title level={2} className="ba-h3">
                {t('settings.security.selfServiceReset')}
              </Typography.Title>
              {d.selfServiceReset.ok && d.selfServiceReset.value ? (
                <SelfServiceResetForm policy={d.selfServiceReset.value} canEdit={d.canEdit} />
              ) : (
                <SourceState result={d.selfServiceReset} systemName={t('systems.ID')} onRetry={() => void security.refetch()} />
              )}
            </div>
          </Space>
        </Card>
        <Card title={<h2 className="ba-card-title">{t('settings.security.guests.title')}</h2>}>
          {d.guestInvitations.ok && d.guestInvitations.value ? (
            <GuestInvitationsForm policy={d.guestInvitations.value} canEdit={d.canEdit} />
          ) : (
            <SourceState result={d.guestInvitations} systemName={t('systems.ID')} onRetry={() => void security.refetch()} />
          )}
        </Card>
        {d.profileFields && (
          <Card title={<h2 className="ba-card-title">{t('settings.security.profileFields.title')}</h2>}>
            {d.profileFields.ok && d.profileFields.value ? (
              <ProfileFieldsForm policy={d.profileFields.value} canEdit={d.canEdit} />
            ) : (
              <SourceState result={d.profileFields} systemName={t('systems.ID')} onRetry={() => void security.refetch()} />
            )}
          </Card>
        )}
        <IdleTimeoutCard canEdit={d.canEdit} />
        {d.products.map((p) => (
          <ProductSecurityCard key={p.product} me={me} p={p} onRetry={() => void security.refetch()} />
        ))}
      </Space>
    </div>
  );
}

type Field = { key: string; type: 'number' | 'bool'; min?: number; max?: number; optional?: boolean };

/** The policy fields BlueAdmin edits; the others (passkey attestation, allowed authenticators) stay as BlueID has them. */
const policyFields: Record<string, Field[]> = {
  password: [
    { key: 'minLength', type: 'number', min: 8, max: 128 },
    { key: 'requireClasses', type: 'number', min: 0, max: 4 },
    { key: 'blocklistEnabled', type: 'bool' },
    { key: 'maxAgeDays', type: 'number', min: 1, max: 730, optional: true },
    { key: 'history', type: 'number', min: 0, max: 24 },
  ],
  mfa: [
    { key: 'required', type: 'bool' },
    { key: 'emailOtpAllowed', type: 'bool' },
    { key: 'rememberDeviceDays', type: 'number', min: 0, max: 90 },
    { key: 'appPasswordsAllowed', type: 'bool' },
  ],
  tokens: [
    { key: 'accessTokenMinutes', type: 'number', min: 5, max: 60, optional: true },
    { key: 'refreshTokenDays', type: 'number', min: 1, max: 90, optional: true },
  ],
};

function PolicyForm({ kind, policy, canEdit }: { kind: string; policy: Record<string, unknown>; canEdit: boolean }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const save = useSetBlueIdPolicy();
  const [form] = Form.useForm<Record<string, unknown>>();
  const fields = policyFields[kind] ?? [];
  return (
    <Form
      form={form}
      layout="vertical"
      disabled={!canEdit}
      initialValues={policy}
      onFinish={(v) => {
        const values = Object.fromEntries(fields.map((f) => [f.key, v[f.key] ?? null]).filter(([k, x]) => x !== policy[k as string]));
        if (Object.keys(values).length === 0) return;
        void save.mutateAsync({ kind, values }).then(
          () => void message.success(t('settings.security.saved')),
          (e: unknown) => void message.error(errorText(t, e)),
        );
      }}
    >
      {fields.map((f) => {
        const label = t(`settings.security.field.${kind}.${f.key}`);
        const fallback = kind === 'tokens' ? policy[`default${f.key[0].toUpperCase()}${f.key.slice(1)}`] : undefined;
        return f.type === 'bool' ? (
          <Form.Item key={f.key} name={f.key} label={label} valuePropName="checked">
            <Switch aria-label={label} />
          </Form.Item>
        ) : (
          <Form.Item
            key={f.key}
            name={f.key}
            label={label}
            extra={f.optional ? t(kind === 'tokens' ? 'settings.security.emptyDefault' : 'settings.security.emptyNever', { value: fallback ?? '' }) : undefined}
            rules={f.optional ? [] : [{ required: true, message: t('users.required') }]}
          >
            <InputNumber min={f.min} max={f.max} precision={0} aria-label={label} />
          </Form.Item>
        );
      })}
      {canEdit && (
        <Button type="primary" htmlType="submit" loading={save.isPending}>
          {t('settings.security.save')}
        </Button>
      )}
    </Form>
  );
}

function ProductSecurityCard({ me, p, onRetry }: { me: Me; p: ProductSettings; onRetry: () => void }) {
  const patch = usePatchSettings(p.product);
  return (
    <Card title={p.name}>
      {p.settings.ok && p.settings.value ? (
        <DescriptorForm doc={p.settings.value} canEdit={p.canEdit} locale={me.locale} timeZone={me.timeZone} onSave={(values, etag) => patch.mutateAsync({ values, etag })} />
      ) : (
        <SourceState result={p.settings} systemName={p.name} onRetry={onRetry} />
      )}
    </Card>
  );
}
