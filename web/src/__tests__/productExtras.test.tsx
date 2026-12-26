import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App, ConfigProvider } from 'antd';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import type { Me } from '../api/me';
import i18n from '../i18n';
import { MAX_MANIFEST, readManifest } from '../lib/addinManifest';
import { missingInSettings, missingOnCard, missingReports } from '../lib/contractFeatures';
import { GroupMailTab } from '../modules/groups/GroupMailTab';
import { AddinsPage } from '../modules/settings/AddinsPage';
import { ProductCardTab } from '../modules/users/ProductCardTab';

const has = (...keys: string[]) => keys.map((key) => ({ key }));

describe('parts of the contract a product may not have yet', () => {
  it('are named for a mailbox, of a person or shared', () => {
    expect(missingOnCard('MAIL', false, has('quotaGb'))).toEqual(['mailboxAccess', 'webAccess', 'addressList']);
    expect(missingOnCard('MAIL', false, has('fullAccess', 'webAccess', 'showInAddressList'))).toEqual([]);
    expect(missingOnCard('MAIL', true, has('fullAccess'))).toEqual(['autoReply', 'sentItems']);
    expect(missingOnCard('MAIL', false, [])).toEqual([]);
    expect(missingOnCard('DRIVE', false, has('quotaGb'))).toEqual([]);
  });
  it('are named for settings and reports', () => {
    expect(missingInSettings('MAIL', has('quotaGb'))).toEqual(['calendarSharing']);
    expect(missingInSettings('MAIL', has('calendarExternalSharing'))).toEqual([]);
    const active = (...keys: string[]) => [{ name: 'activeUsers', columns: has('date', 'activeUsers', ...keys) }];
    expect(missingReports('MAIL', active())).toEqual(['emailApps']);
    expect(missingReports('MAIL', [{ name: 'emailApps', columns: [] }])).toEqual([]);
    expect(missingReports('OFFICE', active())).toEqual(['platforms']);
    expect(missingReports('OFFICE', active('activeUsersDesktop'))).toEqual([]);
    expect(missingReports('CHAT', active())).toEqual([]);
  });
});

describe('a manifest file', () => {
  const file = (text: string) => ({ text: () => Promise.resolve(text) });
  it('is read as JSON or refused with what is wrong', async () => {
    await expect(readManifest(file('\uFEFF{"id":"a"}'))).resolves.toEqual({ id: 'a' });
    await expect(readManifest(file('[1]'))).rejects.toEqual({ code: 'manifest_invalid' });
    await expect(readManifest(file('<xml/>'))).rejects.toEqual({ code: 'manifest_invalid' });
    await expect(readManifest(file(' '.repeat(MAX_MANIFEST + 1)))).rejects.toEqual({ code: 'manifest_too_large' });
    await expect(readManifest({ text: () => Promise.reject(new Error('gone')) })).rejects.toEqual({ code: 'file_unreadable' });
  });
});

const me = (...permissions: string[]) => ({ sub: 'me', locale: 'en', timeZone: 'UTC', units: [], prefs: {}, permissions }) as unknown as Me;
let writes: { method: string; url: string; body: unknown; ifMatch: string | null }[] = [];

function serve(routes: Record<string, unknown>) {
  vi.spyOn(globalThis, 'fetch').mockImplementation((input, init) => {
    const url = String(input);
    const method = init?.method ?? 'GET';
    if (method !== 'GET') writes.push({ method, url, body: init?.body ? JSON.parse(String(init.body)) : undefined, ifMatch: new Headers(init?.headers).get('If-Match') });
    const hit = Object.keys(routes).filter((k) => `${method} ${url}`.startsWith(k)).sort((a, b) => b.length - a.length)[0];
    return Promise.resolve(hit ? new Response(JSON.stringify(routes[hit]), { status: 200 }) : new Response('{"code":"http_500"}', { status: 500 }));
  });
}

const show = (ui: ReactNode) =>
  render(
    <ConfigProvider theme={{ token: { motion: false } }}>
      <App>
        <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
          <MemoryRouter>{ui}</MemoryRouter>
        </QueryClientProvider>
      </App>
    </ConfigProvider>,
  );

const source = (system: string, value: unknown) => ({ ok: true, state: 'Ok', system, value });
const refused = (system: string, state: string, code: string | null) => ({ ok: false, state, system, code });

describe('pages of what the products gained', () => {
  beforeAll(async () => {
    vi.stubEnv('NODE_ENV', 'development');
    window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
    globalThis.ResizeObserver ??= class {
      observe() {}
      unobserve() {}
      disconnect() {}
    };
    await i18n.changeLanguage('en');
  });
  afterAll(() => vi.unstubAllEnvs());
  beforeEach(() => {
    writes = [];
  });
  afterEach(async () => {
    cleanup();
    await act(() => new Promise((r) => setTimeout(r, 0)));
    vi.restoreAllMocks();
  });

  it('a card says which parts the product does not have, and nothing once it has them', async () => {
    const card = (...keys: string[]) => ({ product: 'MAIL', name: 'BlueMail', adminCenterUrl: null, canEdit: false, card: source('MAIL', { etag: '"1"', fields: keys.map((key) => ({ key, type: 'bool', label: key, value: true, editable: false })) }) });
    const tab = <ProductCardTab me={me('UsersRead')} userId="u1" resource={false} product="MAIL" name="BlueMail" adminCenterUrl={null} />;
    serve({ 'GET /api/users/u1/cards/MAIL': card('fullAccess', 'webAccess') });
    show(tab);
    await screen.findByText('Not supported yet by BlueMail: hiding from the address book');
    cleanup();
    serve({ 'GET /api/users/u1/cards/MAIL': card('fullAccess', 'webAccess', 'showInAddressList') });
    show(tab);
    await screen.findByText('showInAddressList');
    expect(screen.queryByText(/Not supported yet/)).toBeNull();
  });

  it('a group BlueMail has not heard of yet is no error', async () => {
    serve({ 'GET /api/groups/g1/mail': refused('MAIL', 'NotFound', 'group_not_found'), 'GET /api/contacts': { contacts: source('MAIL', []), nextCursor: null } });
    show(<GroupMailTab id="g1" />);
    await screen.findByText(/BlueMail does not know this group yet/);
  });

  it('a contact is taken out of a group with the version that was read', async () => {
    const mail = { id: 'g1', allowExternalSenders: false, whoCanPost: 'DOMAIN', contacts: [{ id: 'c1', displayName: 'Dealer', email: 'd@x.example' }, { id: 'c2', displayName: 'Shop', email: 's@x.example' }], otherExternalMembers: [], etag: '"7"' };
    serve({ 'GET /api/groups/g1/mail': source('MAIL', mail), 'PATCH /api/groups/g1/mail': mail, 'GET /api/contacts': { contacts: source('MAIL', []), nextCursor: null } });
    show(<GroupMailTab id="g1" />);
    fireEvent.click(await screen.findByRole('button', { name: 'Remove Dealer' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Remove' }));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]).toEqual({ method: 'PATCH', url: '/api/groups/g1/mail', body: { contacts: ['c2'] }, ifMatch: '"7"' });
  });

  it('add-ins that are off on the server say so instead of an empty list', async () => {
    serve({ 'GET /api/addins': { addins: refused('OFFICE', 'Rejected', 'addins_disabled'), nextCursor: null } });
    show(<AddinsPage me={me('ProductOffice')} />);
    await screen.findByText(/turned off on the BlueOffice server/);
    expect(screen.queryByRole('button', { name: /Deploy an add-in/ })).toBeNull();
  });

  it('an admin who cannot look up people deploys to everyone only', async () => {
    const addin = { id: 'a', name: 'Lookup', publisher: 'IT', version: '1.0.0', apps: [], permissions: [{ value: 'selection', label: 'Read what is selected' }], origins: [], trusted: false, enabled: true, assignment: null, installs: 0, manifestUrl: null };
    serve({ 'GET /api/addins': { addins: source('OFFICE', []), nextCursor: null }, 'POST /api/addins/check': addin, 'POST /api/addins': addin });
    show(<AddinsPage me={me('ProductOffice')} />);
    fireEvent.click(await screen.findByRole('button', { name: /Deploy an add-in/ }));
    fireEvent.click(await screen.findByRole('radio', { name: 'A manifest address' }));
    fireEvent.change(await screen.findByLabelText('Address of the manifest'), { target: { value: 'https://a.test/m.json' } });
    fireEvent.click(screen.getByRole('button', { name: 'Check' }));
    await screen.findByText('Read what is selected');
    expect(screen.getByRole<HTMLInputElement>('radio', { name: 'Specific people or groups' }).disabled).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Deploy' }));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]).toMatchObject({ url: '/api/addins', body: { manifestUrl: 'https://a.test/m.json', trusted: false, assignment: { mode: 'AVAILABLE', scope: 'EVERYONE' } } });
  });
});
