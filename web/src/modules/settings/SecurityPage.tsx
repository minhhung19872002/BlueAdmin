import { useState } from 'react';
import { App, Button, Card, Form, InputNumber, Spin, Switch } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { usePatchSettings, useSecuritySettings, useSetBlueIdPolicy, type ProductSettings } from '../../api/products';
import { DescriptorForm } from '../../components/DescriptorForm';
import { useKeptForm } from '../../components/KeptForm';
import { SourceState } from '../../components/SourceState';
import { SelfServiceResetForm } from './SelfServiceResetForm';
import { SettingsList, type Setting } from '../../components/SettingsList';
import { OrgSettingsHeader } from './OrgSettingsHeader';
import { ErrorView } from '../../components/Pages';
import { IdleTimeoutCard } from './IdleTimeoutCard';
import { CollaborationGuestsForm } from './CollaborationGuestsForm';
import { GuestInvitationsForm } from './GuestInvitationsForm';
import { ProfileCardForm } from './ProfileCardForm';
import { ProfileFieldsForm } from './ProfileFieldsForm';
import { SupportAccessCard } from './SupportAccessCard';
import { useFollowSaved } from '../../lib/savedValues';
import { useUnsaved } from '../../lib/unsavedForms';
import { useSaveFailed } from './useSaveFailed';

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
  const retry = () => void security.refetch();
  const desc = (k: string) => t(`settings.desc.${k}`);
  const items: Setting[] = [
    ...blueId.map(([key, kind, source]) => ({
      key,
      title: t(`settings.security.${key}`),
      description: desc(key),
      content: source.ok && source.value ? <PolicyForm kind={kind} policy={source.value} canEdit={d.canEdit} /> : <SourceState result={source} systemName={t('systems.ID')} onRetry={retry} />,
    })),
    {
      key: 'selfServiceReset',
      title: t('settings.security.selfServiceReset'),
      description: desc('selfServiceReset'),
      content:
        d.selfServiceReset.ok && d.selfServiceReset.value ? (
          <SelfServiceResetForm policy={d.selfServiceReset.value} canEdit={d.canEdit} />
        ) : (
          <SourceState result={d.selfServiceReset} systemName={t('systems.ID')} onRetry={retry} />
        ),
    },
    {
      key: 'guests',
      title: t('settings.security.guests.title'),
      description: desc('guests'),
      content:
        d.guestInvitations.ok && d.guestInvitations.value ? (
          <GuestInvitationsForm policy={d.guestInvitations.value} canEdit={d.canEdit} />
        ) : (
          <SourceState result={d.guestInvitations} systemName={t('systems.ID')} onRetry={retry} />
        ),
    },
    ...(d.collaborationGroups
      ? [
          {
            key: 'groupGuests',
            title: t('settings.security.groupGuests.title'),
            description: desc('groupGuests'),
            content:
              d.collaborationGroups.ok && d.collaborationGroups.value ? (
                <CollaborationGuestsForm policy={d.collaborationGroups.value} canEdit={d.canEdit} />
              ) : (
                <SourceState result={d.collaborationGroups} systemName={t('systems.ID')} onRetry={retry} />
              ),
          },
        ]
      : []),
    ...(d.profileFields
      ? [
          {
            key: 'profileFields',
            title: t('settings.security.profileFields.title'),
            description: desc('profileFields'),
            content:
              d.profileFields.ok && d.profileFields.value ? (
                <ProfileFieldsForm policy={d.profileFields.value} canEdit={d.canEdit} />
              ) : (
                <SourceState result={d.profileFields} systemName={t('systems.ID')} onRetry={retry} />
              ),
          },
        ]
      : []),
    ...(d.profileCard
      ? [
          {
            key: 'profileCard',
            title: t('profileCard.title'),
            description: desc('profileCard'),
            content:
              d.profileCard.ok && d.profileCard.value ? (
                <ProfileCardForm policy={d.profileCard.value} canEdit={d.canEdit} />
              ) : (
                <SourceState result={d.profileCard} systemName={t('systems.ID')} onRetry={retry} />
              ),
          },
        ]
      : []),
    { key: 'idle', title: t('settings.security.idle.title'), description: desc('idle'), content: <IdleTimeoutCard canEdit={d.canEdit} /> },
    { key: 'supportAccess', title: t('supportAccess.title'), description: desc('supportAccess'), content: <SupportAccessCard me={me} /> },
    ...d.products.map((p) => ({ key: p.product, title: p.name, description: t('settings.desc.productSecurity', { name: p.name }), content: <ProductSecurityCard me={me} p={p} onRetry={retry} /> })),
  ];
  return (
    <div className="ba-page">
      <OrgSettingsHeader page="security" />
      <SettingsList label={t('nav.settings.security')} items={items} />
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
  const failed = useSaveFailed();
  const save = useSetBlueIdPolicy();
  const draft = useKeptForm<Record<string, unknown>>(`policy:${kind}`);
  const [form] = Form.useForm<Record<string, unknown>>();
  useFollowSaved(form, policy);
  const [dirty, setDirty] = useState(canEdit && !!draft.kept);
  useUnsaved(dirty);
  const fields = policyFields[kind] ?? [];
  return (
    <Form
      form={form}
      layout="vertical"
      disabled={!canEdit}
      initialValues={canEdit ? { ...policy, ...draft.kept } : policy}
      onValuesChange={() => setDirty(true)}
      onFinish={(v) => {
        const values = Object.fromEntries(fields.map((f) => [f.key, v[f.key] ?? null]).filter(([k, x]) => x !== (policy[k as string] ?? null)));
        if (Object.keys(values).length === 0) return setDirty(false);
        void save.mutateAsync({ kind, values }).then(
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
        <DescriptorForm keepAs={`settings:${p.product}:security`} doc={p.settings.value} canEdit={p.canEdit} locale={me.locale} timeZone={me.timeZone} onSave={(values, etag) => patch.mutateAsync({ values, etag })} />
      ) : (
        <SourceState result={p.settings} systemName={p.name} onRetry={onRetry} />
      )}
    </Card>
  );
}
