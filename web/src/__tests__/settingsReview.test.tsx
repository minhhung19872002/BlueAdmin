import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { App } from 'antd';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import '../i18n';
import { isDomainName, pickedColor, resetPolicyChange, samlClaims } from '../lib/settingsForms';
import { BlockedApps } from '../modules/settings/BlockedApps';
import { CrossTenantPage } from '../modules/settings/CrossTenantPage';
import { IdleTimeoutCard } from '../modules/settings/IdleTimeoutCard';
import { IntegratedAppsPage } from '../modules/settings/IntegratedAppsPage';
import { BrandingForm } from '../modules/settings/OrgForms';
import { OrgProfilePage } from '../modules/settings/OrgProfilePage';
import { SelfServiceResetForm } from '../modules/settings/SelfServiceResetForm';

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status });
const ok = <T,>(value: T) => ({ ok: true, state: 'Ok', system: 'ID', value });

/** Answers by "METHOD path" (longest match first); records every write. */
function serve(routes: Record<string, () => Response>) {
  const writes: { url: string; method: string; body: unknown }[] = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation((input, init) => {
    const url = String(input);
    const method = init?.method ?? 'GET';
    if (method !== 'GET') writes.push({ url, method, body: init?.body ? JSON.parse(String(init.body)) : undefined });
    const key = Object.keys(routes).filter((k) => `${method} ${url}`.startsWith(k)).sort((a, b) => b.length - a.length)[0];
    return Promise.resolve(key ? routes[key]!() : json({ code: 'not_found' }, 404));
  });
  return writes;
}

const show = (node: ReactNode) =>
  render(
    <App>
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter>{node}</MemoryRouter>
      </QueryClientProvider>
    </App>,
  );

beforeAll(() => {
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  globalThis.ResizeObserver ??= class {
    observe() {}
    unobserve() {}
    disconnect() {}
  };
});
afterEach(() => vi.restoreAllMocks());

const policy = { enabled: true, appliesTo: 'GROUPS' as const, groupIds: ['g1', 'g2'], emailMethods: ['ALTERNATE_EMAIL'], secondFactor: 'REQUIRED' as const };

describe('settings rules', () => {
  it('turning self-service reset off leaves its groups and methods alone', () => {
    expect(resetPolicyChange(policy, { enabled: false })).toEqual({ enabled: false });
    expect(resetPolicyChange(policy, { ...policy, appliesTo: 'ALL' })).toEqual({ appliesTo: 'ALL', groupIds: [] });
    expect(resetPolicyChange(policy, { ...policy })).toEqual({});
  });

  it('tells a domain from an address', () => {
    for (const d of ['partner.example', 'miền.vn', 'a.b-c.com']) expect(isDomainName(d)).toBe(true);
    for (const d of ['partner', '@partner.example', 'a@b.vn', 'https://b.vn', 'b.vn/x', 'b..vn', 'a b.vn']) expect(isDomainName(d)).toBe(false);
  });

  it('a cleared color is no color', () => {
    expect(pickedColor({ cleared: true, toHexString: () => '#0b4f2a00' })).toBeNull();
    expect(pickedColor({ cleared: false, toHexString: () => '#0b4f2a' })).toBe('#0b4f2a');
  });

  it('keeps what BlueID sent about a SAML app', () => {
    const attributes = [{ name: 'mail', value: 'user.mail' }];
    expect(samlClaims({ id: '1', nameIdFormat: 'persistent', attributes })).toEqual({ nameIdFormat: 'persistent', attributes });
  });
});

describe('settings pages', () => {
  it('names the groups of the policy, and turning it off sends only that', async () => {
    const writes = serve({
      'GET /api/groups?': () => json({ groups: ok([]) }),
      'GET /api/groups/g1': () => json({ group: { id: 'g1', displayName: 'Sales' } }),
      'GET /api/groups/g2': () => json({ code: 'group_not_found' }, 404),
      'PUT /api/settings/security/blueid/self-service-reset': () => json({}),
    });
    show(<SelfServiceResetForm policy={policy} canEdit />);
    expect(await screen.findByText('Sales')).toBeTruthy();
    expect(await screen.findByText('The group no longer exists.')).toBeTruthy();
    fireEvent.click(screen.getByRole('switch'));
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]!.body).toEqual({ values: { enabled: false } });
  }, 30_000);

  it('says that blocked apps and the idle timeout could not be read', async () => {
    serve({ 'GET /api/': () => json({ code: 'http_500' }, 500) });
    show(
      <>
        <BlockedApps />
        <IdleTimeoutCard canEdit />
      </>,
    );
    await waitFor(() => expect(screen.getAllByRole('button', { name: 'Try again' })).toHaveLength(2));
    expect(screen.queryByText('No blocked apps')).toBeNull();
  }, 30_000);

  it('the switch of a SAML app sends its claims back', async () => {
    const attributes = [{ name: 'mail', value: 'user.mail' }];
    const saml = { id: 'a1', name: 'Payroll', entityId: 'urn:pay', acsUrl: 'https://pay.example/acs', assignmentRequired: false, enabled: true, assignments: 0, launchUrl: null, sloUrl: null, provisioning: null, signingCertificate: null, encryptionCertificate: null, encryptionMethod: null, nameIdFormat: 'persistent', attributes };
    const writes = serve({
      'GET /api/apps': () => json({ apps: ok({ idp: { entityId: 'e', ssoUrl: 's', metadataUrl: 'm', sloUrl: null, certificates: [] }, saml: [saml], oidc: [] }), canEdit: true }),
      'GET /api/apps/a1/assignments': () => json({ code: 'http_500' }, 500),
      'GET /api/groups?': () => json({ groups: ok([]) }),
      'PUT /api/apps/saml/a1': () => json(saml),
    });
    show(<IntegratedAppsPage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Payroll' }));
    expect(await screen.findByRole('button', { name: 'Try again' })).toBeTruthy();
    expect(screen.queryByText('Nobody is assigned')).toBeNull();
    fireEvent.click(screen.getByRole('switch', { name: 'Only assigned users and groups can sign in' }));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]!.body).toMatchObject({ nameIdFormat: 'persistent', attributes, assignmentRequired: true, enabled: true });
  }, 30_000);

  it('saving a partner keeps default switches not saved yet', async () => {
    const settings = { inboundAllowed: true, inboundTrustMfa: false, outboundAllowed: true, externalAccessInbound: false, externalAccessOutbound: false, directConnectInbound: false, directConnectOutbound: false };
    const answer = (partners: unknown[]) => json({ policy: ok({ default: settings, partners }), canEdit: true });
    serve({
      'GET /api/settings/cross-tenant': () => answer([]),
      'PUT /api/settings/cross-tenant': () => answer([{ tenantId: 't2', name: 'Partner', settings }]),
    });
    show(<CrossTenantPage />);
    const trust = await screen.findByRole('switch', { name: 'Trust multifactor authentication done in their organization' });
    fireEvent.click(trust);
    expect(trust.getAttribute('aria-checked')).toBe('true');
    fireEvent.click(screen.getByRole('button', { name: 'Add an organization' }));
    const dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByLabelText('Domain of the organization'), { target: { value: 'partner.example' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save' }));
    expect(await screen.findByRole('cell', { name: 'Partner' })).toBeTruthy();
    expect(trust.getAttribute('aria-checked')).toBe('true');
  }, 30_000);

  it('another saved setting keeps tiles not saved yet', async () => {
    const profile = (concealNames: boolean) =>
      json({ settings: ok({ name: 'Acme', defaultLocale: 'vi', defaultTimeZone: 'UTC', usersMayConsent: true, profile: null }), brandingValue: ok({}), tenant: ok({ id: 't', name: 'Acme', defaultLocale: 'vi' }), editTenant: { available: true }, branding: { available: true }, tiles: [{ id: '1', name: 'Wiki', url: 'https://wiki.example' }], concealNames, canEdit: true, adoptionScore: true });
    serve({ 'GET /api/settings/profile': () => profile(false), 'PUT /api/settings/profile/prefs': () => profile(true), 'GET /api/settings/services': () => json([]) });
    show(<OrgProfilePage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Custom app tiles' }));
    fireEvent.change(await screen.findByDisplayValue('Wiki'), { target: { value: 'Handbook' } });
    fireEvent.click(screen.getByRole('button', { name: 'Report privacy', hidden: true }));
    const conceal = await screen.findByRole('switch', { name: 'Show pseudonyms instead of names in usage reports' });
    fireEvent.click(conceal);
    await waitFor(() => expect(conceal.getAttribute('aria-checked')).toBe('true'));
    fireEvent.click(screen.getByRole('button', { name: 'Custom app tiles', hidden: true }));
    expect(await screen.findByDisplayValue('Handbook')).toBeTruthy();
  }, 30_000);

  it('clearing the accent color sends none', async () => {
    const writes = serve({ 'PUT /api/settings/profile/branding': () => json({}) });
    const { container } = show(<BrandingForm branding={{ displayName: null, accentColor: '#0b4f2a', signInMessage: null, termsUrl: null, privacyUrl: null, hasLogo: false, hasBackground: false }} canEdit />);
    fireEvent.click(container.querySelector('.ant-color-picker-trigger')!);
    fireEvent.click(await screen.findByRole('button', { name: 'Clear color' }));
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]!.body).toMatchObject({ accentColor: null });
  }, 30_000);
});
