import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { App } from 'antd';
import { StrictMode, type ReactNode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import { ApiError } from '../api/client';
import { meKey, type Me } from '../api/me';
import { useUserFilters } from '../api/users';
import { DescriptorForm, type FieldDescriptor } from '../components/DescriptorForm';
import { HelpPanel } from '../components/HelpPanel';
import '../i18n';
import { keepForm, looksSecret, readKeptForm } from '../lib/keptForm';
import { DirectorySyncPage } from '../modules/health/DirectorySyncPage';
import { OrgUnitsPage } from '../modules/roles/OrgUnitsPage';
import { RolesPage } from '../modules/roles/RolesPage';
import { AppPermissions } from '../modules/settings/AppPermissions';
import { GuestInvitationsForm } from '../modules/settings/GuestInvitationsForm';
import { ProfileCardForm } from '../modules/settings/ProfileCardForm';
import { SecurityPage } from '../modules/settings/SecurityPage';
import { SelfServiceResetForm } from '../modules/settings/SelfServiceResetForm';
import { MigrationPage } from '../modules/setup/MigrationPage';
import { UserPanel } from '../modules/users/UserPanel';

const me = { sub: 'ann', locale: 'en', timeZone: 'UTC', permissions: [] } as unknown as Me;
const can = (...permissions: string[]) => ({ ...me, permissions }) as Me;
const ok = <T,>(value: T) => ({ ok: true, state: 'Ok', system: 'ID', value });

type Call = { method: string; url: string; body: Record<string, unknown> };
/** Answers a request; undefined = 500. Returns the writes. */
function serve(answer: (method: string, url: string) => [number, unknown] | undefined) {
  const writes: Call[] = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation((input, init) => {
    const method = init?.method ?? 'GET';
    if (method !== 'GET') writes.push({ method, url: String(input), body: init?.body ? JSON.parse(String(init.body)) : undefined });
    const [status, body] = answer(method, String(input)) ?? [500, { code: 'http_500' }];
    return Promise.resolve(new Response(JSON.stringify(body), { status }));
  });
  return writes;
}
/** A fresh load of the page, as after the trip to BlueID; `as` = who is signed in. */
function open(page: ReactNode, { path = '/', as = me } = {}) {
  cleanup();
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData(meKey, as);
  return render(
    <StrictMode>
      <App>
        <QueryClientProvider client={client}>
          <MemoryRouter initialEntries={[path]}>{page}</MemoryRouter>
        </QueryClientProvider>
      </App>
    </StrictMode>,
  );
}
const stored = () => Object.values({ ...sessionStorage }).join();
const press = (name: string | RegExp) => fireEvent.click(screen.getByRole('button', { name }));
const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } });
const back = /typed before signing in again is back/;
const retype = /never kept/;
const reauth: [number, unknown] = [401, { code: 'reauth_required' }];

beforeAll(() => {
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  globalThis.ResizeObserver ??= class { observe() {} unobserve() {} disconnect() {} } as unknown as typeof ResizeObserver;
});
afterEach(() => {
  vi.restoreAllMocks();
  sessionStorage.clear();
});

describe('members of a unit', () => {
  const unit = { id: 'o1', parentId: null, name: 'Branch', path: 'Branch' };
  it('turns the pages, and goes back when the last person of a later page is removed', async () => {
    let zoe = true;
    const person = (id: string) => ({ id, displayName: id, userPrincipalName: `${id}@acme.test` });
    serve((method, url) => {
      if (method !== 'GET') {
        zoe = false;
        return [200, {}];
      }
      if (url === '/api/org-units') return [200, { units: ok([unit]), canEdit: true }];
      const second = url.includes('membersCursor=c%2F2');
      return [200, { unit, members: ok(second ? (zoe ? [person('Zoe')] : []) : [person('Ann')]), membersNextCursor: second || !zoe ? null : 'c/2', admins: ok([]), scopableRoles: [], canEdit: true, canEditMembers: true, groups: ok([]), moreGroups: false, canEditGroups: false }];
    });
    open(<OrgUnitsPage me={me} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Branch' }));
    await screen.findByText('Ann');
    press('Next');
    await screen.findByText('Zoe');
    expect(screen.queryByText('Ann')).toBeNull();
    press('Remove Zoe');
    fireEvent.click(await screen.findByRole('button', { name: 'Remove' }));
    await screen.findByText('Ann');
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Previous' })).toBeNull());
  }, 30_000);
});

it('says that saved filters did not load, until they do', async () => {
  let works = false;
  serve(() => (works ? [200, [{ id: 'f1', name: 'Sales' }]] : undefined));
  const Names = () => <>{useUserFilters().list.data?.map((f) => f.name)}</>;
  open(<Names />);
  expect(await screen.findByText('Your saved filters could not be loaded')).toBeTruthy();
  works = true;
  press('Try again');
  await screen.findByText('Sales');
  // jsdom never ends an animation: on its way out counts as gone.
  await waitFor(() => expect(document.querySelector('.ant-notification-notice:not(.ant-notification-fade-leave)')).toBeNull());
}, 30_000);

describe('help panel', () => {
  it('has the search only with SupportRead', async () => {
    serve(() => [200, []]);
    open(<HelpPanel me={can('SupportRead')} />);
    press('Help & support');
    expect(await screen.findByLabelText('Describe what you need')).toBeTruthy();

    open(<HelpPanel me={can('SupportWrite')} />);
    press('Help & support');
    expect(await screen.findByLabelText('Description')).toBeTruthy();
    expect(screen.queryByLabelText('Describe what you need')).toBeNull();

    open(<HelpPanel me={can('UsersRead')} />);
    expect(screen.queryByRole('button', { name: 'Help & support' })).toBeNull();
  }, 30_000);
});

it('names the known fields of a sync report and leaves the others', async () => {
  const client = { id: 'a1', name: 'LDAP', kind: 'agent', enabled: true, online: true, lastUsedAt: null, createdAt: '2026-01-01T00:00:00Z', lastSyncReport: {
    mode: 'full', startedAt: '2026-01-01T00:00:00Z', finishedAt: '2026-01-01T00:01:00Z', intervalSeconds: 900, ouSkips: 3,
    users: { read: 40, created: 2, updated: 1, unchanged: 37, disabled: 0, failed: 1 }, groups: { read: 5, created: 0, updated: 0, unchanged: 5, failed: 0 },
    errors: ['user ann@acme.test: no mail'],
  } };
  serve(() => [200, { problems: ok([]), provisioning: ok({ clients: [client], scimBaseUrl: null }), federation: ok({ providers: [] }) }]);
  open(<DirectorySyncPage me={me} />);
  expect(await screen.findByText('Users – Read: 40 · Created: 2 · Updated: 1 · Unchanged: 37 · Disabled: 0 · Failed: 1')).toBeTruthy();
  expect(screen.getByText('Groups – Read: 5 · Created: 0 · Updated: 0 · Unchanged: 5 · Failed: 0')).toBeTruthy();
  expect(screen.getByText(/^Run: full · Finished: /)).toBeTruthy();
  expect(screen.getByText('ouSkips: 3')).toBeTruthy();
  expect(screen.getByText('Errors: 1')).toBeTruthy();
  expect(screen.getByText('user ann@acme.test: no mail')).toBeTruthy();
}, 30_000);

describe('what is typed survives a fresh sign-in', () => {
  it('only for ten minutes, and only for the admin who typed it', () => {
    keepForm('x', 'ann', { a: 1 }, false, 0);
    expect(readKeptForm('x', 'ann', 1000)?.values).toEqual({ a: 1 });
    expect(readKeptForm('x', 'bob', 1000)).toBeUndefined();
    expect(readKeptForm('x', 'ann', 10 * 60_000 + 1)).toBeUndefined();
    sessionStorage.setItem('ba-kept-form:x', '{broken');
    expect(readKeptForm('x', 'ann')).toBeUndefined();
    expect(['apiKey', 'smtp.password', 'webhookSecret', 'accessToken'].every(looksSecret)).toBe(true);
    expect(['monkey', 'keyboard', 'name'].some(looksSecret)).toBe(false);
  });

  it('policies of the security page', async () => {
    let fresh = false;
    const none = { ok: false, state: 'Unavailable', system: 'ID' };
    const writes = serve((method, url) => {
      if (url.startsWith('/api/settings/services')) return [200, []];
      if (method !== 'GET') return fresh ? [200, {}] : reauth;
      return [200, { passwordPolicy: ok({ minLength: 10, requireClasses: 3, blocklistEnabled: true, maxAgeDays: null, history: 5 }), defaultMfa: none, tokenPolicy: none, selfServiceReset: none, guestInvitations: none, profileFields: null, profileCard: null, products: [], canEdit: true }];
    });
    const page = () => open(<SecurityPage me={me} />, { path: '/?setting=passwordPolicy' });
    page();
    fireEvent.change(await screen.findByLabelText('Minimum length'), { target: { value: '14' } });
    expect(screen.queryByText(back)).toBeNull();
    press('Save');
    await waitFor(() => expect(stored()).toContain('14'));

    fresh = true;
    page();
    expect(await screen.findByText(back)).toBeTruthy();
    expect((screen.getByLabelText('Minimum length') as HTMLInputElement).value).toBe('14');
    expect(sessionStorage.length).toBe(0);
    press('Save');
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]!.body).toEqual({ values: { minLength: 14 } });
    await waitFor(() => expect(screen.queryByText(back)).toBeNull());
  }, 30_000);

  it('guest, reset and profile card policies', async () => {
    serve((method) => (method === 'GET' ? undefined : reauth));
    const guests = <GuestInvitationsForm canEdit policy={{ whoMayInvite: 'ADMINS', domainMode: 'BLOCK', domains: ['old.example'] }} />;
    open(guests);
    fireEvent.click(screen.getByRole('radio', { name: /^Nobody/ }));
    press('Save');
    await waitFor(() => expect(stored()).toContain('NOBODY'));
    open(guests);
    expect((screen.getByRole('radio', { name: /^Nobody/ }) as HTMLInputElement).checked).toBe(true);
    expect(screen.getByText(back)).toBeTruthy();

    const reset = <SelfServiceResetForm canEdit policy={{ enabled: true, appliesTo: 'ALL', groupIds: [], emailMethods: ['PRIMARY_EMAIL'], secondFactor: 'REQUIRED' }} />;
    open(reset);
    fireEvent.click(screen.getByRole('switch'));
    press('Save');
    await waitFor(() => expect(stored()).toContain('"enabled":false'));
    open(reset);
    expect(screen.getByRole('switch').getAttribute('aria-checked')).toBe('false');
    expect(screen.getByText(back)).toBeTruthy();

    const available = ['a', 'b'].map((name) => ({ name, label: `Field ${name}` }));
    const card = <ProfileCardForm canEdit policy={{ fields: ['a', 'b'], available, isDefault: false } as unknown as Parameters<typeof ProfileCardForm>[0]['policy']} />;
    open(card);
    fireEvent.click(screen.getAllByRole('button', { name: /Field a/ }).at(-1)!);
    press('Save');
    await waitFor(() => expect(stored()).toContain('["b"]'));
    open(card);
    expect(screen.getByText(back)).toBeTruthy();
    expect(screen.queryByText('Field a')).toBeNull();
    expect(screen.getByText('Field b')).toBeTruthy();
  }, 30_000);

  it('settings a product describes, with the names of chosen people and without what looks like a secret', async () => {
    const field = (key: string, type: string, value: unknown): FieldDescriptor => ({ key, type, label: key, value, editable: true });
    const doc = { etag: 'e1', fields: [field('greeting', 'string', 'Hi'), field('apiKey', 'string', ''), field('gone', 'string', ''), field('contact', 'user', null)] };
    serve((_, url) => (url.startsWith('/api/users?') ? [200, { users: ok([{ id: 'u1', displayName: 'Zoe', userPrincipalName: 'zoe@acme.test' }]) }] : undefined));
    const form = (d: typeof doc, onSave: () => Promise<unknown>) => open(<DescriptorForm keepAs="t" doc={d} canEdit locale="en" timeZone="UTC" onSave={onSave} />);
    form(doc, () => Promise.reject(new ApiError(401, 'reauth_required')));
    type('greeting', 'Hello');
    type('apiKey', 'hunter2');
    type('gone', 'x');
    fireEvent.change(screen.getByRole('combobox', { name: 'contact' }), { target: { value: 'zo' } });
    fireEvent.click(await screen.findByText('Zoe (zoe@acme.test)'));
    press('Save');
    await waitFor(() => expect(stored()).toContain('Hello'));
    expect(stored()).not.toContain('hunter2');

    const save = vi.fn(() => Promise.resolve());
    form({ etag: 'e2', fields: doc.fields.filter((f) => f.key !== 'gone') }, save);
    expect(screen.getByText(back)).toBeTruthy();
    expect(screen.getByText(retype)).toBeTruthy();
    expect(screen.getByText('Zoe (zoe@acme.test)')).toBeTruthy();
    press('Save');
    await waitFor(() => expect(save).toHaveBeenCalledWith({ greeting: 'Hello', contact: { id: 'u1', displayName: 'Zoe (zoe@acme.test)' } }, 'e2'));
    await waitFor(() => expect(screen.queryByText(back)).toBeNull());
  }, 30_000);

  const connection = { id: 'c1', kind: 'M365', name: 'Old tenant', directoryId: '0'.repeat(36), clientId: '1'.repeat(36), hasSecret: true, secretExpiresAt: '2027-03-01T10:00:00Z', check: null, etag: 'e1' };
  const overview: [number, unknown] = [200, { connections: ok({ items: [connection] }), batches: ok({ items: [] }), nextCursor: null }];

  it('a new migration connection, never its secret or key', async () => {
    serve((method) => (method === 'GET' ? overview : reauth));
    open(<MigrationPage />);
    fireEvent.click(await screen.findByText('Connections'));
    press(/Add connection/);
    let form = within(await screen.findByRole('dialog'));
    const fill = (label: string | RegExp, value: string) => fireEvent.change(form.getByLabelText(label), { target: { value } });
    fill('Name', 'Contoso');
    fill(/Directory/, 'a'.repeat(36));
    fill(/client\) ID/i, 'b'.repeat(36));
    fireEvent.change(document.querySelector('input[type=password]')!, { target: { value: 'hunter2' } });
    fireEvent.click(form.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(stored()).toContain('Contoso'));
    expect(stored()).not.toContain('hunter2');

    open(<MigrationPage />);
    form = within(await screen.findByRole('dialog'));
    expect(form.getByText(back)).toBeTruthy();
    expect(form.getByText(retype)).toBeTruthy();
    expect((form.getByLabelText('Name') as HTMLInputElement).value).toBe('Contoso');
    expect(document.querySelector<HTMLInputElement>('input[type=password]')!.value).toBe('');
    expect(sessionStorage.length).toBe(0);

    // The Google key is a whole file of secrets: also left out.
    fireEvent.click(form.getByRole('radio', { name: /Google/ }));
    fireEvent.change(await form.findByLabelText('Service account key (JSON)'), { target: { value: '{"private_key":"hunter3"}' } });
    fireEvent.click(form.getByRole('button', { name: /Save$/ }));
    await waitFor(() => expect(stored()).toContain('GOOGLE'));
    expect(stored()).not.toContain('hunter3');
  }, 60_000);

  it('a changed migration connection', async () => {
    let fresh = false;
    const writes = serve((method) => (method === 'GET' ? overview : fresh ? [200, connection] : reauth));
    open(<MigrationPage />);
    fireEvent.click(await screen.findByText('Connections'));
    fireEvent.click(await screen.findByRole('button', { name: 'Edit' }));
    fireEvent.change(await screen.findByLabelText('Name'), { target: { value: 'New name' } });
    press('Save');
    await waitFor(() => expect(stored()).toContain('New name'));

    fresh = true;
    open(<MigrationPage />);
    const form = within(await screen.findByRole('dialog'));
    expect(form.getByText(back)).toBeTruthy();
    expect(form.queryByText(retype)).toBeNull();
    fireEvent.click(form.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]!.body).toEqual({ name: 'New name' });
  }, 30_000);

  const zoe = { id: 'u1', displayName: 'Zoe', userPrincipalName: 'zoe@acme.test', accountEnabled: true, accountType: 'MEMBER', addresses: [], createdAt: '2026-01-01T00:00:00Z' };
  const yes = { available: true, awaitingRequest: null };
  const role = (code: string) => ({ code, displayName: code, description: null, privileged: false, permissions: [], holders: ok([]) });
  const roles = {
    roles: [role('HELPDESK_ADMIN'), role('USER_ADMIN')], myRoles: [], assign: yes, scopeByOrgUnit: yes,
    productRoles: ok([{ product: 'MAIL', resource: 'r', resourceId: 'p1', code: 'archivist', displayName: 'Archivist', description: null, assignableTo: ['USER'], holders: ok([]) }]),
  };
  const pick = async (box: HTMLElement, text: string, option: string) => {
    fireEvent.mouseDown(box);
    fireEvent.change(box, { target: { value: text } });
    fireEvent.click(await screen.findByText(option, { selector: '.ant-select-item-option-content' }));
  };
  const zoeText = 'Zoe (zoe@acme.test)';

  it('a role being given on the roles page, of BlueID and of a product', async () => {
    let fresh = false;
    const writes = serve((method, url) => (method !== 'GET' ? (fresh ? [200, {}] : reauth) : url.startsWith('/api/users?') ? [200, { users: ok([zoe]) }] : [200, roles]));
    open(<RolesPage />);
    fireEvent.click(await screen.findByRole('button', { name: /Assign a role$/ }));
    let form = within(await screen.findByRole('dialog'));
    await pick(form.getByRole('combobox', { name: 'Role' }), 'Help', 'Helpdesk administrator');
    await pick(form.getByRole('combobox', { name: 'Person' }), 'zo', zoeText);
    fireEvent.click(form.getByRole('button', { name: 'Assign' }));
    await waitFor(() => expect(stored()).toContain('HELPDESK_ADMIN'));

    fresh = true;
    open(<RolesPage />);
    form = within(await screen.findByRole('dialog'));
    expect(form.getByText(back)).toBeTruthy();
    expect(form.getByText('Helpdesk administrator')).toBeTruthy();
    expect(form.getByText(zoeText)).toBeTruthy();
    expect(sessionStorage.length).toBe(0);
    fireEvent.click(form.getByRole('button', { name: 'Assign' }));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]!.body).toEqual({ role: 'HELPDESK_ADMIN', userId: 'u1' });

    keepForm('assign-role', 'ann', { product: { resourceId: 'p1', code: 'archivist' }, person: { value: 'u1', label: zoeText } });
    open(<RolesPage />);
    form = within(await screen.findByRole('dialog', { name: /Archivist/ }));
    fireEvent.click(form.getByRole('button', { name: 'Assign' }));
    await waitFor(() => expect(writes).toHaveLength(3));
    expect(writes[2]!.body).toEqual({ resourceId: 'p1', role: 'archivist', userId: 'u1' });

    // A role that is gone meanwhile: nothing opens.
    keepForm('assign-role', 'ann', { product: { resourceId: 'p1', code: 'gone' }, person: { value: 'u1', label: zoeText } });
    open(<RolesPage />);
    await screen.findByText('Archivist');
    expect(screen.queryByRole('dialog')).toBeNull();
  }, 60_000);

  it('a role being given in a unit', async () => {
    const unit = { id: 'o1', parentId: null, name: 'Branch', path: 'Branch' };
    const admin = can('RolesWrite');
    let fresh = false;
    const writes = serve((method, url) => {
      if (method !== 'GET') return fresh ? [200, {}] : reauth;
      if (url.startsWith('/api/users?')) return [200, { users: ok([zoe]) }];
      if (url === '/api/org-units') return [200, { units: ok([unit]), canEdit: true }];
      return [200, { unit, members: ok([]), membersNextCursor: null, admins: ok([]), scopableRoles: ['HELPDESK_ADMIN'], canEdit: false, canEditMembers: false, groups: ok([]), moreGroups: false, canEditGroups: false }];
    });
    open(<OrgUnitsPage me={admin} />, { as: admin });
    fireEvent.click(await screen.findByRole('button', { name: 'Branch' }));
    await pick(await screen.findByRole('combobox', { name: 'Role' }), '', 'Helpdesk administrator');
    await pick(screen.getByRole('combobox', { name: 'Person' }), 'zo', zoeText);
    press('Assign');
    await waitFor(() => expect(stored()).toContain('HELPDESK_ADMIN'));

    fresh = true;
    open(<OrgUnitsPage me={admin} />, { as: admin });
    expect(await screen.findByText(zoeText)).toBeTruthy();
    expect(screen.getByText(back)).toBeTruthy();
    press('Assign');
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]!.body).toEqual({ role: 'HELPDESK_ADMIN', userId: 'u1' });
  }, 60_000);

  it('a role being given from a person, for that person only', async () => {
    const admin = can('UsersRead', 'RolesWrite');
    serve((method, url) => {
      if (method !== 'GET') return reauth;
      if (url === '/api/roles') return [200, roles];
      const id = /^\/api\/users\/(u\d)$/.exec(url)?.[1];
      return id ? [200, { user: { ...zoe, id }, eTag: 'e', manager: ok(null), directReports: ok([]), groups: ok([]), licenses: ok([]), roles: ok([]), signIns: ok([]), products: [] }] : undefined;
    });
    const panel = (id: string) => open(<UserPanel me={admin} id={id} onClose={() => undefined} />, { as: admin });
    panel('u1');
    fireEvent.click(await screen.findByRole('button', { name: 'Manage roles' }));
    await pick(await screen.findByRole('combobox', { name: 'Choose a role' }), '', 'Helpdesk administrator');
    press('Assign');
    await waitFor(() => expect(stored()).toContain('HELPDESK_ADMIN'));
    const kept = { ...sessionStorage };

    panel('u1');
    expect(await screen.findByText(back)).toBeTruthy();
    expect(await screen.findByText('Helpdesk administrator')).toBeTruthy();

    Object.entries(kept).forEach(([k, v]) => sessionStorage.setItem(k, String(v)));
    panel('u2');
    await screen.findByRole('button', { name: 'Manage roles' });
    expect(screen.queryByText(back)).toBeNull();
  }, 60_000);

  it('permissions being granted to an app', async () => {
    let fresh = false;
    const app = { applicationId: 'a1', name: 'Planner', clientId: 'c1', publisher: null, addedAt: '2026-01-01T00:00:00Z' };
    const writes = serve((method) => (method === 'GET' ? [200, { external: ok([app]), consents: ok([]), canEdit: true }] : fresh ? [200, {}] : reauth));
    open(<AppPermissions />);
    fireEvent.click((await screen.findAllByRole('button', { name: /Planner/ }))[0]!);
    let form = within(await screen.findByRole('dialog'));
    const scopes = form.getByRole('combobox');
    fireEvent.change(scopes, { target: { value: 'tasks.read ' } });
    fireEvent.click(form.getAllByRole('button').at(-1)!);
    await waitFor(() => expect(stored()).toContain('tasks.read'));

    fresh = true;
    open(<AppPermissions />);
    form = within(await screen.findByRole('dialog'));
    expect(form.getByText(back)).toBeTruthy();
    fireEvent.click(form.getAllByRole('button').at(-1)!);
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]!.body).toMatchObject({ applicationId: 'a1', scopes: ['openid', 'profile', 'tasks.read'] });
  }, 60_000);
});
