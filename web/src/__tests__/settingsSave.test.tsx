import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { App, ConfigProvider } from 'antd';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import type { Me } from '../api/me';
import type { TenantSettings } from '../api/products';
import '../i18n';
import { changedValues, untouchedValues } from '../lib/savedValues';
import { NetworkPage } from '../modules/health/NetworkPage';
import { CrossTenantPage } from '../modules/settings/CrossTenantPage';
import { CollaborationGuestsForm } from '../modules/settings/CollaborationGuestsForm';
import { GuestInvitationsForm } from '../modules/settings/GuestInvitationsForm';
import { IntegratedAppsPage } from '../modules/settings/IntegratedAppsPage';
import { EditOrgModal } from '../modules/settings/OrgForms';
import { OrgProfilePage } from '../modules/settings/OrgProfilePage';
import { SecurityPage } from '../modules/settings/SecurityPage';
import { MigrationPage } from '../modules/setup/MigrationPage';

const me = { sub: 'me', locale: 'en', timeZone: 'UTC', permissions: [] } as unknown as Me;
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
    return Promise.resolve(key ? routes[key]!() : json({ code: 'http_500' }, 500));
  });
  return writes;
}

const page = (node: ReactNode, client: QueryClient, path: string) => (
  <ConfigProvider theme={{ token: { motion: false } }}>
    <App>
      <QueryClientProvider client={client}>
        <MemoryRouter initialEntries={[path]}>{node}</MemoryRouter>
      </QueryClientProvider>
    </App>
  </ConfigProvider>
);
function show(node: ReactNode, path = '/') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const view = render(page(node, client, path));
  return { client, again: (next: ReactNode) => view.rerender(page(next, client, path)) };
}

const type = (label: string, value: string, box: HTMLElement = document.body) => fireEvent.change(within(box).getByLabelText(label), { target: { value } });
const click = (name: string, box: HTMLElement = document.body) => fireEvent.click(within(box).getByRole('button', { name }));
const asked = () => (screen.queryAllByText('Discard your changes?')[0] ?? null);

beforeAll(() => {
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  globalThis.ResizeObserver ??= class {
    observe() {}
    unobserve() {}
    disconnect() {}
  };
});
afterEach(() => vi.restoreAllMocks());

const org: TenantSettings = {
  name: 'Acme', defaultLocale: 'vi', defaultTimeZone: 'UTC', usersMayConsent: true,
  profile: { street: '1 Main', city: 'Hue', helpdesk: null },
} as unknown as TenantSettings;
const profile = (over: object = {}) => ({
  settings: ok(org), brandingValue: ok({ displayName: 'Acme', hasLogo: false, hasBackground: false }), tenant: ok({ id: 't', name: 'Acme', defaultLocale: 'vi' }),
  editTenant: { available: true }, branding: { available: true }, tiles: [{ id: '1', name: 'Wiki', url: 'https://wiki.example' }], concealNames: false, canEdit: true, adoptionScore: true, ...over,
});

describe('a settings form saves only what changed', () => {
  it('finds changes inside groups, and an empty field is not a change', () => {
    const saved = { name: 'Acme', profile: { city: 'Hue', phone: null, helpdesk: null } };
    expect(changedValues({ name: 'Acme', profile: { city: 'Hue', phone: '', helpdesk: { title: undefined } } }, saved)).toEqual({});
    expect(changedValues({ name: 'Acme', profile: { city: '', phone: '', helpdesk: { title: 'IT' } } }, saved)).toEqual({ profile: { city: '', helpdesk: { title: 'IT' } } });
  });

  it('newer values reach only the fields nobody touched', () => {
    expect(untouchedValues({ a: 1, b: 5, c: { d: 'x' } }, { a: 1, b: 2, c: { d: 'x' } }, { a: 9, b: 8, c: { d: 'y' } })).toEqual({ a: 9, c: { d: 'y' } });
  });

  it('the organization: the city alone', async () => {
    const writes = serve({ 'PATCH /api/settings/profile/organization': () => json(profile()) });
    const closed = vi.fn();
    show(<EditOrgModal settings={org} onClose={closed} />);
    type('City', 'Đà Nẵng');
    click('Save');
    await waitFor(() => expect(closed).toHaveBeenCalled());
    expect(writes.map((w) => w.body)).toEqual([{ profile: { city: 'Đà Nẵng' } }]);
  }, 30_000);

  it('a policy another admin changed meanwhile keeps their change', async () => {
    const writes = serve({ 'PUT /api/settings/security/blueid/guest-invitations': () => json({}) });
    const before = { whoMayInvite: 'MEMBERS' as const, ownersMayInvite: false, domainMode: 'ALL' as const, domains: [] };
    const view = show(<GuestInvitationsForm policy={before} canEdit />);
    view.again(<GuestInvitationsForm policy={{ ...before, whoMayInvite: 'ADMINS' }} canEdit />);
    fireEvent.click(await screen.findByRole('checkbox', { name: 'Group owners may invite guests to the groups they own' }));
    click('Save');
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]!.body).toEqual({ values: { ownersMayInvite: true } });
  }, 30_000);

  it('guests kept out of collaboration groups for the whole organization', async () => {
    const writes = serve({ 'PUT /api/settings/security/blueid/collaboration-groups': () => json({}) });
    show(<CollaborationGuestsForm policy={{ guestsMayAccess: true }} canEdit />);
    fireEvent.click(await screen.findByRole('checkbox', { name: 'Guests can use what is in the collaboration groups they belong to' }));
    click('Save');
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]!.body).toEqual({ values: { guestsMayAccess: false } });
  }, 30_000);
});

describe('what the server refuses is under its field', () => {
  it('of the organization', async () => {
    serve({ 'PATCH /api/settings/profile/organization': () => json({ code: 'email_invalid', field: 'profile.technicalContactEmail' }, 400) });
    show(<EditOrgModal settings={org} onClose={() => undefined} />);
    type('City', 'Huế');
    click('Save');
    await waitFor(() => expect(document.querySelector('.ant-form-item-explain-error')).toBeTruthy());
    const item = document.querySelector('.ant-form-item-explain-error')!.closest('.ant-form-item')!;
    expect(item.querySelector('input')!.id).toContain('technicalContactEmail');
  }, 30_000);

  it('of a BlueID policy', async () => {
    serve({
      'GET /api/settings/security': () => json({ passwordPolicy: ok({ minLength: 8, requireClasses: 0, history: 0 }), defaultMfa: ok({}), tokenPolicy: ok({}), selfServiceReset: ok({}), guestInvitations: ok({}), products: [], canEdit: true }),
      'PUT /api/settings/security/blueid/password': () => json({ code: 'field_invalid', field: 'history' }, 400),
    });
    show(<SecurityPage me={me} />, '/?setting=passwordPolicy');
    const history = await waitFor(() => {
      const input = document.getElementById('history') as HTMLInputElement | null;
      if (!input) throw new Error('not yet');
      return input;
    });
    fireEvent.change(history, { target: { value: '5' } });
    click('Save');
    await waitFor(() => expect(history.closest('.ant-form-item')!.textContent).toContain("The value doesn't meet the field's rules."));
  }, 30_000);

  it('of a launcher tile, and closing without saving gives the tiles up', async () => {
    serve({ 'GET /api/settings/profile': () => json(profile()), 'PUT /api/settings/profile/prefs': () => json({ code: 'url_must_be_https', field: 'tiles[0].url' }, 400) });
    show(<OrgProfilePage />, '/?setting=tiles');
    const url = await screen.findByDisplayValue('https://wiki.example');
    fireEvent.change(url, { target: { value: 'http://wiki.example' } });
    click('Save');
    await waitFor(() => expect(url.getAttribute('aria-invalid')).toBe('true'));
    expect(url.closest('td')!.textContent).toContain('The address must start with https://.');
    click('Close');
    expect(asked()).toBeTruthy();
    click('Discard');
    await waitFor(() => expect(screen.queryByDisplayValue('http://wiki.example')).toBeNull());
    click('Custom app tiles');
    expect(await screen.findByDisplayValue('https://wiki.example')).toBeTruthy();
  }, 30_000);

  it('and a save over what another admin changed says so and keeps what was typed', async () => {
    serve({
      'GET /api/settings/profile': () => json(profile({ tilesVersion: 'shown' })),
      'PUT /api/settings/profile/prefs': () => json({ code: 'etag_mismatch' }, 412),
    });
    show(<OrgProfilePage />, '/?setting=tiles');
    fireEvent.change(await screen.findByDisplayValue('Wiki'), { target: { value: 'My wiki' } });
    click('Save');
    expect(await screen.findByText('Someone else changed this. Reload to see the latest.')).toBeTruthy();
    expect(screen.getByDisplayValue('My wiki')).toBeTruthy();
    const put = vi.mocked(fetch).mock.calls.find(([, init]) => init?.method === 'PUT')!;
    expect((put[1]!.headers as Record<string, string>)['If-Match']).toBe('shown');
  }, 30_000);

  it('and an office another admin deleted meanwhile is saved again from what was typed', async () => {
    const office = (id: string, name: string) => ({ id, name, city: null, country: null, subnets: [], egressRanges: [] });
    let saves = 0;
    const writes = serve({
      'GET /api/health/network/locations': () => json(saves === 0 ? { locations: [office('1', 'Hanoi'), office('2', 'Hue')], canEdit: true, version: 'one' } : { locations: [office('2', 'Hue')], canEdit: true, version: 'two' }),
      'PUT /api/health/network/locations': () => (++saves === 1 ? json({ code: 'etag_mismatch' }, 412) : json({ locations: [], canEdit: true, version: 'three' })),
    });
    const { client } = show(<NetworkPage me={me} />, '/?tab=locations');
    fireEvent.click(await screen.findByRole('button', { name: 'Hanoi' }));
    type('Name', 'Hanoi, floor 2', await screen.findByRole('dialog'));
    click('Save', screen.getByRole('dialog'));
    await waitFor(() => expect(client.getQueryData<{ version: string }>(['network-locations'])?.version).toBe('two'));
    expect(within(screen.getByRole('dialog')).getByDisplayValue('Hanoi, floor 2')).toBeTruthy();
    await waitFor(() => expect(screen.getByRole('dialog').querySelector('.ant-btn-loading')).toBeNull());
    click('Save', screen.getByRole('dialog'));
    await waitFor(() => expect(saves).toBe(2));
    expect((writes.at(-1)!.body as { locations: { name: string }[] }).locations.map((l) => l.name)).toEqual(['Hue', 'Hanoi, floor 2']);
    const sent = vi.mocked(fetch).mock.calls.filter(([, init]) => init?.method === 'PUT').map(([, init]) => (init!.headers as Record<string, string>)['If-Match']);
    expect(sent).toEqual(['one', 'two']);
  }, 30_000);

  it('of a partner organization', async () => {
    const settings = { inboundAllowed: true, inboundTrustMfa: false, outboundAllowed: true, externalAccessInbound: false, externalAccessOutbound: false, directConnectInbound: false, directConnectOutbound: false };
    serve({
      'GET /api/settings/cross-tenant': () => json({ policy: ok({ default: settings, partners: [] }), canEdit: true }),
      'PUT /api/settings/cross-tenant': () => json({ code: 'partner_not_found', field: 'partnerDomain' }, 404),
    });
    show(<CrossTenantPage />);
    click('Add an organization', (await screen.findByText('Partner organizations')).closest('.ant-card') as HTMLElement);
    type('Domain of the organization', 'partner.example');
    click('Save', screen.getByRole('dialog'));
    await waitFor(() => expect(screen.getByLabelText('Domain of the organization').closest('.ant-form-item')!.textContent).toContain('No organization has verified this domain in BlueID.'));
    click('Cancel', screen.getByRole('dialog'));
    expect(asked()).toBeTruthy();
  }, 30_000);

  it('of a notification sender, at the domain', async () => {
    serve({
      'GET /api/settings/profile': () => json(profile()),
      'GET /api/settings/notification-sender': () => json({ address: null, displayName: null, mailConfigured: true, domains: ok(['acme.test']), canEdit: true }),
      'PUT /api/settings/notification-sender': () => json({ code: 'sender_domain_unverified', field: 'address' }, 400),
    });
    show(<OrgProfilePage />, '/?setting=sender');
    fireEvent.click(await screen.findByRole('button', { name: 'Change sender' }));
    fireEvent.click(await screen.findByRole('switch', { name: 'Use an address of your domain' }));
    type('Address', 'alerts');
    const dialog = screen.getByLabelText('Address').closest('[role=dialog]') as HTMLElement;
    click('Save', dialog);
    await waitFor(() => expect(dialog.querySelector('.ant-form-item-explain-error')?.closest('.ant-form-item')!.textContent).toContain('Domain'));
  }, 30_000);
});

describe('closing with unsaved changes asks first', () => {
  it('a setting, until it is saved', async () => {
    serve({ 'GET /api/settings/profile': () => json(profile()), 'PUT /api/settings/profile/branding': () => json(profile()) });
    show(<OrgProfilePage />, '/?setting=branding');
    await screen.findByLabelText('Name on the sign-in page');
    type('Name on the sign-in page', 'Acme Corp');
    click('Close');
    expect(asked()).toBeTruthy();
    click('Keep editing');
    await waitFor(() => expect(asked()).toBeNull());
    expect(screen.getByDisplayValue('Acme Corp')).toBeTruthy();
    click('Save');
    await screen.findByText('Saved');
    click('Close');
    expect(asked()).toBeNull();
    await waitFor(() => expect(screen.queryByLabelText('Name on the sign-in page')).toBeNull());
  }, 30_000);

  it('the provisioning of an app', async () => {
    const saml = { id: 'a1', name: 'Payroll', entityId: 'urn:pay', acsUrl: 'https://pay.example/acs', assignmentRequired: false, enabled: true, assignments: 0, provisioning: null };
    serve({ 'GET /api/apps': () => json({ apps: ok({ idp: { entityId: 'e', ssoUrl: 's', metadataUrl: 'm', certificates: [] }, saml: [saml], oidc: [] }), canEdit: true }) });
    show(<IntegratedAppsPage />);
    click('Payroll', (await screen.findByRole('button', { name: 'Payroll' })).parentElement!);
    type('SCIM endpoint (https)', 'https://pay.example/scim');
    click('Close');
    expect(asked()).toBeTruthy();
    expect(screen.getByDisplayValue('https://pay.example/scim')).toBeTruthy();
  }, 30_000);

  it('a migration connection, whose refused field is marked', async () => {
    serve({
      'GET /api/migration': () => json({ connections: ok({ items: [] }), batches: ok({ items: [] }), nextCursor: null }),
      'POST /api/migration/connections': () => json({ code: 'field_invalid', field: 'directoryId' }, 400),
    });
    show(<MigrationPage />);
    fireEvent.click(await screen.findByText('Connections'));
    fireEvent.click(await screen.findByRole('button', { name: /Add connection/ }));
    const dialog = await screen.findByRole('dialog');
    type('Name', 'Source', dialog);
    type('Directory (tenant) ID', '11111111-1111-1111-1111-111111111111', dialog);
    type('Application (client) ID', '11111111-1111-1111-1111-111111111111', dialog);
    type('Client secret', 'made-up', dialog);
    click('Save', dialog);
    await waitFor(() => expect(within(dialog).getByLabelText('Directory (tenant) ID').closest('.ant-form-item')!.textContent).toContain("doesn't meet"));
    click('Cancel', dialog);
    expect(asked()).toBeTruthy();
  }, 30_000);
});
