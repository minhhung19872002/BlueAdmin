import { useEffect, useRef, useState } from 'react';
import { Alert, App, Button, Checkbox, Drawer, Form, Input, Modal, Radio, Result, Select, Space, Spin, Steps, Tag, Typography } from 'antd';
import { Fact, Facts } from '../../components/Facts';
import { useTranslation } from 'react-i18next';
import { useCapabilities, useDomains, useLicenseOptions, useProvisioning, useUserMutations, useUserTemplates, useUserUnits, type CreateUserResult, type UserTemplate } from '../../api/users';
import { ApiError, signInUrl } from '../../api/client';
import { useRoles } from '../../api/groups';
import { can, type Me } from '../../api/me';
import { dropDraft, keepDraft, readDraft } from '../../lib/addUserDraft';
import { ServicePlans } from '../../components/ServicePlans';
import { SourceState } from '../../components/SourceState';
import { defaultDomainOf, domainOrDefault } from '../../lib/domains';
import { errorText } from '../../components/Gated';
import { Loaded, pickerText } from '../../components/Loaded';
import { reasonText } from '../../lib/reasonText';
import { useDiscardGuard } from '../../lib/useDiscardGuard';
import { countryCode, countryCodePattern, followName, joinedName, localPartPattern } from '../../lib/userForm';
import { ProvisioningList } from './ProvisioningList';

interface Basics {
  givenName?: string;
  familyName?: string;
  displayName: string;
  userNameLocalPart: string;
  domain: string;
  orgUnitId?: string;
  passwordMode: 'auto' | 'manual';
  password?: string;
  forceChange: boolean;
}

interface Profile {
  jobTitle?: string;
  department?: string;
  office?: string;
  mobilePhone?: string;
  usageLocation?: string;
}

/** Add a user (spec 6.2.2): basics → product licenses → profile → review → done with provisioning per product. */
export function AddUserWizard({ me, onClose, onOpenUser, template }: { me: Me; onClose: () => void; onOpenUser: (id: string) => void; template?: UserTemplate }) {
  const { t } = useTranslation();
  // Back from a fresh sign-in (giving a role needs one): continue at the review, or at the password when one was typed.
  const [draft] = useState(() => (template ? undefined : readDraft()));
  useEffect(dropDraft, []);
  const guard = useDiscardGuard(onClose);
  const { changed } = guard;
  // What came back from the sign-in was typed too.
  useEffect(() => {
    if (draft) changed();
  }, [draft, changed]);
  const [step, setStep] = useState(draft?.basics.passwordMode === 'auto' ? 3 : 0);
  const [basics, setBasics] = useState<Basics | undefined>(draft?.basics);
  // A template fills licences and profile; the admin can still change everything before creating.
  const [licenses, setLicenses] = useState<string[]>(draft?.licenses ?? template?.licenses ?? []);
  /** Apps turned off, by license. */
  const [plansOff, setPlansOff] = useState<Record<string, string[]>>(draft?.plansOff ?? {});
  const [roles, setRoles] = useState<string[]>(draft?.roles ?? []);
  const [profile, setProfile] = useState<Profile>(() => draft?.profile ?? ({
    jobTitle: template?.jobTitle ?? undefined,
    department: template?.department ?? undefined,
    office: template?.office ?? undefined,
    usageLocation: template?.usageLocation ?? undefined,
  }));
  const [result, setResult] = useState<CreateUserResult>();
  // Done page of the Microsoft 365 admin center (docs/11 M-063): print the details, save the choices as a template, add another person.
  const [templateName, setTemplateName] = useState<string | null>(null);
  // An admin of some organizational units adds people there only; licenses and roles are given for the whole organization (docs/11 M-146).
  const inUnits = !can(me, 'UsersWrite');
  const units = useUserUnits(inUnits);
  const unitList = units.data?.ok ? (units.data.value ?? []) : [];
  const onlyUnit = unitList.length === 1 ? unitList[0].id : undefined;
  const templates = useUserTemplates(!inUnits);
  const { message } = App.useApp();
  const [basicsForm] = Form.useForm<Basics>();
  const [profileForm] = Form.useForm<Profile>();
  /** The display name last made from the first and last name. */
  const madeName = useRef(joinedName(draft?.basics.familyName, draft?.basics.givenName));
  const domains = useDomains();
  const options = useLicenseOptions(!inUnits);
  const plansOf = (sku: string) => options.data?.seats.value?.find((s) => s.sku === sku)?.servicePlans;
  const caps = useCapabilities();
  const m = useUserMutations();
  const mayGiveRoles = can(me, 'RolesWrite');
  const roleList = useRoles(mayGiveRoles);
  const roleName = (code: string) => t(`roles.name.${code}`, { defaultValue: roleList.data?.roles.find((r) => r.code === code)?.displayName ?? code });
  const provisioning = useProvisioning(inUnits ? null : (result?.user.id ?? null), true, result?.provisioningProducts ?? []);
  // Polling has stopped and a product still has not picked up the licence: say so rather than "No license" as if final.
  const notYet = provisioning.notYet;
  const verified = domains.data?.ok ? (domains.data.value ?? []) : [];
  const templateDomain = template?.domain && verified.some((d) => d.name === template.domain) ? template.domain : undefined;
  const defaultDomain = templateDomain ?? defaultDomainOf(verified);
  const passwordAwaiting = caps.data?.setPassword.awaitingRequest;

  // Domains usually arrive after the form is shown: fill the default once, unless the admin already chose one.
  useEffect(() => {
    if (step === 0 && defaultDomain && !basicsForm.getFieldValue('domain')) basicsForm.setFieldValue('domain', defaultDomain);
  }, [step, defaultDomain, basicsForm]);

  useEffect(() => {
    if (step === 0 && onlyUnit && !basicsForm.getFieldValue('orgUnitId')) basicsForm.setFieldValue('orgUnitId', onlyUnit);
  }, [step, onlyUnit, basicsForm]);

  const create = async () => {
    if (!basics) return;
    const r = await m.create.mutateAsync({
      userNameLocalPart: basics.userNameLocalPart,
      domain: basics.domain,
      orgUnitId: basics.orgUnitId,
      displayName: basics.displayName,
      givenName: basics.givenName,
      familyName: basics.familyName,
      ...profile,
      licenses,
      disabledPlans: Object.fromEntries(Object.entries(plansOff).filter(([sku, off]) => licenses.includes(sku) && off.length > 0)),
      roles,
      password: { mode: basics.passwordMode, value: basics.password, forceChange: basics.forceChange },
    });
    guard.clean();
    setResult(r);
    setStep(4);
  };

  const finish = async () => {
    try {
      await create();
    } catch (e) {
      // BlueAdmin asks before the account is made, so nothing is half done. The error itself shows under the review.
      if (!(e instanceof ApiError && e.code === 'reauth_required') || !basics) return;
      keepDraft({ basics, licenses, plansOff, profile: { ...profile }, roles });
      window.location.assign(signInUrl('/users?add=1', true));
    }
  };

  const addAnother = () => {
    setResult(undefined);
    setBasics(undefined);
    setRoles([]);
    setPlansOff({});
    // Set one by one: after a "Back", the form's own initial values are the person just added, typed password included.
    basicsForm.setFieldsValue({
      familyName: undefined, givenName: undefined, displayName: undefined, userNameLocalPart: undefined, password: undefined,
      domain: defaultDomain, orgUnitId: onlyUnit, passwordMode: 'auto', forceChange: true,
    });
    madeName.current = '';
    // The rest of the profile often fits the next person; a mobile number never does.
    setProfile((p) => ({ ...p, mobilePhone: undefined }));
    profileForm.setFieldValue('mobilePhone', undefined);
    m.create.reset();
    setStep(0);
  };

  const saveTemplate = async () => {
    if (!templateName?.trim() || !basics) return;
    try {
      await templates.create.mutateAsync({
        name: templateName.trim(),
        domain: basics.domain,
        licenses,
        usageLocation: profile.usageLocation ?? null,
        jobTitle: profile.jobTitle ?? null,
        department: profile.department ?? null,
        office: profile.office ?? null,
      });
      void message.success(t('users.wizard.templateSaved', { name: templateName.trim() }));
      setTemplateName(null);
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  const steps = ['basics', ...(inUnits ? [] : ['licenses']), 'profile', 'review', 'done'].map((k) => ({ title: t(`users.wizard.step.${k}`) }));

  return (
    <Drawer open size={720} title={template ? t('users.templates.addFrom', { name: template.name }) : t('users.add')} onClose={guard.close} mask={{ closable: !result?.password }} destroyOnHidden>
      <Steps size="small" current={inUnits && step > 0 ? step - 1 : step} items={steps} className="ba-steps" />
      {step === 0 && (
        <Form<Basics>
          form={basicsForm}
          layout="vertical"
          initialValues={basics ?? { domain: defaultDomain, passwordMode: 'auto', forceChange: true }}
          onValuesChange={(values, all) => {
            changed();
            if (!('givenName' in values || 'familyName' in values)) return;
            const made = joinedName(all.familyName, all.givenName);
            basicsForm.setFieldValue('displayName', followName(all.displayName, madeName.current, made));
            madeName.current = made;
          }}
          onFinish={(v) => {
            // The default domain may not be in the form yet (it is filled after the domains arrive): use it directly.
            setBasics({ ...v, domain: domainOrDefault(v.domain, defaultDomain)! });
            setStep(inUnits ? 2 : 1);
          }}
        >
          {domains.data && !domains.data.ok && <SourceState result={domains.data} systemName={t('systems.ID')} onRetry={() => void domains.refetch()} />}
          <Loaded query={domains} />
          <Space.Compact block>
            <Form.Item name="familyName" label={t('users.field.familyName')} className="ba-grow">
              <Input maxLength={128} />
            </Form.Item>
            <Form.Item name="givenName" label={t('users.field.givenName')} className="ba-grow">
              <Input maxLength={128} />
            </Form.Item>
          </Space.Compact>
          <Form.Item name="displayName" label={t('users.field.displayName')} rules={[{ required: true, whitespace: true, message: t('users.required') }]}>
            <Input maxLength={256} />
          </Form.Item>
          <Form.Item label={t('users.field.userName')} required>
            <Space.Compact block>
              <Form.Item name="userNameLocalPart" noStyle rules={[{ required: true, message: t('users.required') }, { pattern: localPartPattern, message: t('error.user_name_invalid') }]}>
                <Input aria-label={t('users.field.userName')} />
              </Form.Item>
              {/* A validator rather than required: antd would put aria-required on the Select wrapper, which has no role (WCAG 4.1.2). */}
              <Form.Item name="domain" noStyle rules={[{ validator: (_, v) => (domainOrDefault(v as string | undefined, defaultDomain) ? Promise.resolve() : Promise.reject(new Error(t('users.required')))) }]}>
                <Select aria-label={t('users.field.domain')} className="ba-domain-select" loading={domains.isPending} notFoundContent={pickerText(t, domains, domains.data?.ok)} options={verified.map((d) => ({ value: d.name, label: `@${d.unicodeName ?? d.name}` }))} />
              </Form.Item>
            </Space.Compact>
          </Form.Item>
          {inUnits && (
            <>
              {units.data && !units.data.ok && <SourceState result={units.data} systemName={t('systems.ID')} onRetry={() => void units.refetch()} />}
              <Loaded query={units} />
              <Form.Item
                name="orgUnitId"
                label={t('users.wizard.unit')}
                extra={t('users.wizard.unitHelp')}
                required
                rules={[{ validator: (_, v) => (v ? Promise.resolve() : Promise.reject(new Error(t('users.required')))) }]}
              >
                <Select aria-label={t('users.wizard.unit')} showSearch={{ optionFilterProp: 'label' }} loading={units.isPending} notFoundContent={pickerText(t, units, units.data?.ok)} options={unitList.map((u) => ({ value: u.id, label: u.name }))} />
              </Form.Item>
            </>
          )}
          <Typography.Title level={3} className="ba-h3">
            {t('users.wizard.password')}
          </Typography.Title>
          {passwordAwaiting && <Alert type="info" showIcon title={t('users.wizard.passwordAwaiting', { request: passwordAwaiting })} className="ba-gap" />}
          <Form.Item name="passwordMode">
            <Radio.Group disabled={!!passwordAwaiting}>
              <Radio value="auto">{t('users.wizard.passwordAuto')}</Radio>
              <Radio value="manual">{t('users.wizard.passwordManual')}</Radio>
            </Radio.Group>
          </Form.Item>
          <Form.Item noStyle shouldUpdate={(a, b) => a.passwordMode !== b.passwordMode}>
            {({ getFieldValue }) =>
              getFieldValue('passwordMode') === 'manual' && (
                <Form.Item name="password" label={t('users.wizard.passwordValue')} rules={[{ required: true, message: t('users.resetPw.required') }]}>
                  <Input.Password maxLength={256} disabled={!!passwordAwaiting} autoComplete="new-password" />
                </Form.Item>
              )
            }
          </Form.Item>
          <Form.Item name="forceChange" valuePropName="checked">
            <Checkbox disabled={!!passwordAwaiting}>{t('users.wizard.forceChange')}</Checkbox>
          </Form.Item>
          <Typography.Paragraph type="secondary">{t('users.resetPw.noMail')}</Typography.Paragraph>
          {/* Wait for the domains: a click before they arrive fails on the empty domain, then filling the default hides that error. */}
          <Button type="primary" htmlType="submit" loading={domains.isPending} disabled={domains.isPending}>
            {t('common.next')}
          </Button>
        </Form>
      )}
      {step === 1 && (
        <div>
          <Typography.Paragraph>{t('users.wizard.licensesHelp')}</Typography.Paragraph>
          {options.data && !options.data.seats.ok && <SourceState result={options.data.seats} systemName={t('systems.ID')} onRetry={() => void options.refetch()} />}
          {options.isPending && <Spin />}
          <Loaded query={options} />
          <Checkbox.Group
            className="ba-vertical"
            value={licenses}
            onChange={(v) => {
              setLicenses(v as string[]);
              changed();
            }}
            options={(options.data?.options ?? []).map((o) => {
              // Seats left as BlueID counts them (contract 1.23, B-11); none left → cannot be chosen.
              const sub = options.data?.seats.value?.find((s) => s.sku === o.sku);
              const left = sub ? Math.max(0, sub.seats - sub.used) : undefined;
              // A SUSPENDED or EXPIRED subscription keeps its seats at BlueID but gives no service: not offered.
              const ended = !!sub?.status && sub.status !== 'ACTIVE';
              return {
                value: o.sku,
                disabled: (left === 0 || ended) && !licenses.includes(o.sku),
                label: `${o.productName ?? o.product} (${o.sku})${
                  ended
                    ? ' · ' + t(`billing.subscriptionStatus.${sub.status}`, { defaultValue: sub.status })
                    : left === undefined
                      ? ''
                      : ' · ' + t('users.wizard.available', { count: left })
                }`,
              };
            })}
          />
          {(options.data?.options ?? [])
            .filter((o) => licenses.includes(o.sku))
            .map((o) => (
              <div key={o.sku} className="ba-gap">
                {!!plansOf(o.sku)?.length && <Typography.Text strong>{t('billing.apps.of', { name: o.productName ?? o.product })}</Typography.Text>}
                <ServicePlans name={o.productName ?? o.product} plans={plansOf(o.sku)} off={plansOff[o.sku] ?? []} onChange={(off) => {
                  setPlansOff((p) => ({ ...p, [o.sku]: off }));
                  changed();
                }} />
              </div>
            ))}
          <Space className="ba-gap">
            <Button onClick={() => setStep(0)}>{t('common.back')}</Button>
            <Button type="primary" onClick={() => setStep(2)}>
              {t('common.next')}
            </Button>
          </Space>
        </div>
      )}
      {step === 2 && (
        <Form<Profile>
          form={profileForm}
          layout="vertical"
          initialValues={profile}
          onValuesChange={changed}
          onFinish={(v) => {
            setProfile(v);
            setStep(3);
          }}
        >
          {caps.data?.roles.awaitingRequest && <Alert type="info" showIcon className="ba-gap" title={t('users.wizard.rolesAwaiting', { request: caps.data.roles.awaitingRequest })} />}
          {mayGiveRoles && <Loaded query={roleList} />}
          {mayGiveRoles && roleList.data?.assign.available && (
            <Form.Item label={t('users.wizard.roles')} extra={t('users.wizard.rolesHelp')}>
              <Select
                mode="multiple"
                optionFilterProp="label"
                aria-label={t('users.wizard.roles')}
                placeholder={t('users.wizard.noRoles')}
                value={roles}
                onChange={(v) => {
                  setRoles(v);
                  changed();
                }}
                options={roleList.data.roles
                  .filter((r) => !r.privileged || can(me, 'RolesWriteGlobal'))
                  .map((r) => ({ value: r.code, label: roleName(r.code) }))}
              />
            </Form.Item>
          )}
          {(['jobTitle', 'department', 'office', 'mobilePhone', 'usageLocation'] as const).map((f) => (
            <Form.Item
              key={f}
              name={f}
              label={t(`users.field.${f}`)}
              normalize={f === 'usageLocation' ? countryCode : undefined}
              rules={f === 'usageLocation' ? [{ pattern: countryCodePattern, message: t('error.location_invalid') }] : []}
            >
              <Input maxLength={f === 'usageLocation' ? 2 : 128} />
            </Form.Item>
          ))}
          <Space>
            <Button onClick={() => setStep(inUnits ? 0 : 1)}>{t('common.back')}</Button>
            <Button type="primary" htmlType="submit">
              {t('common.next')}
            </Button>
          </Space>
        </Form>
      )}
      {step === 3 && basics && (
        <div>
          <Facts>
            <Fact label={t('users.field.displayName')}>{basics.displayName}</Fact>
            <Fact label={t('users.field.userName')}>{`${basics.userNameLocalPart}@${basics.domain}`}</Fact>
            {inUnits ? (
              <Fact label={t('users.wizard.unit')}>{unitList.find((u) => u.id === basics.orgUnitId)?.name}</Fact>
            ) : (
              <Fact label={t('users.col.licenses')}>
                {licenses.length === 0 ? t('users.unlicensed') : licenses.map((l) => {
                      const off = (plansOf(l) ?? []).filter((p) => plansOff[l]?.includes(p.id));
                      return <Tag key={l}>{off.length > 0 ? t('billing.apps.without', { sku: l, names: off.map((p) => p.name).join(', ') }) : l}</Tag>;
                    })}
              </Fact>
            )}
            {mayGiveRoles && (
              <Fact label={t('users.wizard.roles')}>{roles.length === 0 ? t('users.wizard.noRoles') : roles.map((r) => <Tag key={r}>{roleName(r)}</Tag>)}</Fact>
            )}
            {Object.entries(profile)
              .filter(([, v]) => v)
              .map(([k, v]) => (
                <Fact key={k} label={t(`users.field.${k}`)}>
                  {v}
                </Fact>
              ))}
          </Facts>
          {m.create.isError && <Alert type="error" showIcon className="ba-gap" title={errorText(t, m.create.error)} />}
          <Space className="ba-gap">
            <Button
              onClick={() => {
                // An error about what is now being corrected must not wait at the review.
                m.create.reset();
                setStep(2);
              }}
            >
              {t('common.back')}
            </Button>
            <Button type="primary" loading={m.create.isPending} onClick={() => void finish()}>
              {t('users.wizard.finish')}
            </Button>
          </Space>
        </div>
      )}
      {step === 4 && result && (
        <Result
          className="ba-print-area"
          status="success"
          title={t('users.wizard.created', { name: result.user.displayName })}
          subTitle={result.user.userPrincipalName}
          extra={
            <Space orientation="vertical" className="ba-full">
              {result.password && (
                <>
                  <Alert type="warning" showIcon title={t('users.resetPw.once')} />
                  <Typography.Paragraph copyable={{ text: result.password }} code>
                    {result.password}
                  </Typography.Paragraph>
                </>
              )}
              {result.steps.map((s) => (
                <Typography.Text key={s.step}>
                  {t(`users.wizard.result.${s.step.split(':')[0]}`, { sku: s.step.split(':')[1] ?? '', role: roleName(s.step.split(':')[1] ?? '') })}:{' '}
                  {s.state === 'Ok' ? t('common.done') : s.request ? t('state.AwaitingBlueId', { request: s.request }) : s.state === 'Skipped' ? t('common.skipped') : reasonText(t, s.code ?? s.state)}
                </Typography.Text>
              ))}
              {!inUnits && (
                <>
                  <Typography.Title level={3} className="ba-h3">
                    {t('users.provisioning.title')}
                  </Typography.Title>
                  <Loaded query={provisioning}>
                    <ProvisioningList data={provisioning.data} loading={provisioning.isLoading} />
                  </Loaded>
                </>
              )}
              {notYet.length > 0 && (
                <Alert type="info" showIcon title={t('users.provisioning.notYet', { names: notYet.map((p) => p.name).join(', ') })} />
              )}
              <Space wrap className="ba-no-print">
                <Button onClick={() => window.print()}>{t('users.wizard.print')}</Button>
                {!inUnits && <Button onClick={() => setTemplateName('')}>{t('users.wizard.saveTemplate')}</Button>}
                <Button onClick={addAnother}>{t('users.wizard.addAnother')}</Button>
                <Button onClick={() => onOpenUser(result.user.id)}>{t('users.openUser')}</Button>
                <Button type="primary" onClick={onClose}>
                  {t('common.close')}
                </Button>
              </Space>
            </Space>
          }
        />
      )}
      <Modal
        open={templateName !== null}
        title={t('users.wizard.saveTemplate')}
        okText={t('common.save')}
        cancelText={t('home.cancel')}
        okButtonProps={{ disabled: !templateName?.trim(), loading: templates.create.isPending }}
        onCancel={() => setTemplateName(null)}
        onOk={() => void saveTemplate()}
      >
        <Typography.Paragraph type="secondary">{t('users.wizard.saveTemplateHelp')}</Typography.Paragraph>
        <Input
          aria-label={t('users.wizard.templateName')}
          placeholder={t('users.wizard.templateName')}
          maxLength={64}
          value={templateName ?? ''}
          onChange={(e) => setTemplateName(e.target.value)}
        />
      </Modal>
    </Drawer>
  );
}
