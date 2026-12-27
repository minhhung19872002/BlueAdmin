import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { App, ConfigProvider } from 'antd';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import type { Group } from '../api/groups';
import { meKey, type Me } from '../api/me';
import type { DirectoryGroup, DirectoryUser } from '../api/users';
import i18n from '../i18n';
import { EditGroupModal } from '../modules/groups/GroupForms';
import { ResourcesPage } from '../modules/groups/ResourcesPage';
import { SitesPage } from '../modules/groups/SitesPage';
import { OrgUnitsPage } from '../modules/roles/OrgUnitsPage';
import { RolesPage } from '../modules/roles/RolesPage';
import { ContactImport } from '../modules/users/ContactImport';
import { ContactInfoDrawer } from '../modules/users/ContactInfoDrawer';
import { GuestsPage } from '../modules/users/GuestsPage';
import { ImportUsers } from '../modules/users/ImportUsers';
import { OffboardingWizard } from '../modules/users/OffboardingWizard';
import { UserGroupsDialog } from '../modules/users/UserGroupsDialog';
import { UserPanel } from '../modules/users/UserPanel';
import { UserRolesDialog } from '../modules/users/UserRolesDialog';
import { UsersPage } from '../modules/users/UsersPage';
import { UserTemplatesDrawer } from '../modules/users/UserTemplatesDrawer';

const me = {
  sub: 'me', locale: 'en', timeZone: 'UTC', units: [], prefs: {},
  permissions: ['UsersRead', 'UsersWrite', 'UsersResetPassword', 'GroupsRead', 'GroupsWrite', 'ResourcesWrite', 'RolesRead', 'RolesWrite'],
} as unknown as Me;
const ok = (value: unknown) => ({ ok: true, state: 'Ok', system: 'ID', value });
const yes = { available: true, awaitingRequest: null };
const reauth = Symbol('reauth');
type Routes = Record<string, unknown>;
let writes: { method: string; url: string; body: unknown }[] = [];

/** Answers by "METHOD /path" or "/path" (the longest that fits); anything else fails with 500. A function answers anew each time. */
function serve(routes: Routes) {
  vi.spyOn(globalThis, 'fetch').mockImplementation((input, init) => {
    const url = String(input);
    const method = init?.method ?? 'GET';
    if (method !== 'GET') writes.push({ method, url, body: init?.body ? JSON.parse(String(init.body)) : undefined });
    const hit = Object.keys(routes).filter((k) => (k.startsWith('/') ? method === 'GET' && url.startsWith(k) : `${method} ${url}`.startsWith(k))).sort((a, b) => b.length - a.length)[0];
    let body = hit ? routes[hit] : undefined;
    if (typeof body === 'function') body = (body as () => unknown)();
    if (body === reauth) return Promise.resolve(new Response('{"code":"reauth_required"}', { status: 401 }));
    return Promise.resolve(body === undefined ? new Response('{"code":"http_500"}', { status: 500 }) : new Response(JSON.stringify(body), { status: 200 }));
  });
}

function show(ui: ReactNode) {
  cleanup();
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData(meKey, me);
  return render(
    <ConfigProvider theme={{ token: { motion: false } }}>
      <App>
        <QueryClientProvider client={client}>
          <MemoryRouter>{ui}</MemoryRouter>
        </QueryClientProvider>
      </App>
    </ConfigProvider>,
  );
}

const press = async (name: string | RegExp) => fireEvent.click(await screen.findByRole('button', { name: typeof name === 'string' ? new RegExp(`${name}$`) : name }));
const box = (label: string) => screen.findByLabelText<HTMLInputElement>(label);
const type = async (label: string, value: string) => fireEvent.change(await box(label), { target: { value } });
const cross = () => fireEvent.click([...document.querySelectorAll('.ant-drawer-close, .ant-modal-close')].at(-1)!);
const discard = 'Discard your changes?';
const asked = () => screen.queryByRole('dialog', { name: discard });
const answer = async (button: string) => {
  fireEvent.click(within(await screen.findByRole('dialog', { name: discard })).getByRole('button', { name: button }));
  await waitFor(() => expect(asked()).toBeNull());
};
const pick = async (label: string, text: string, option: string) => {
  const input = await screen.findByRole('combobox', { name: label });
  fireEvent.mouseDown(input);
  if (text) fireEvent.change(input, { target: { value: text } });
  fireEvent.click(await screen.findByText(option, { selector: '.ant-select-item-option-content' }));
};

beforeAll(async () => {
  // In 'test' antd gives every popup the same id, and the names mix up.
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
  sessionStorage.clear();
});

const unit = { id: 'o1', parentId: null, name: 'Branch', path: 'Branch' };
const unitRoutes: Routes = {
  '/api/org-units': { units: ok([unit]), canEdit: true },
  '/api/org-units/o1': { unit, members: ok([]), membersNextCursor: null, admins: ok([]), scopableRoles: ['HELPDESK_ADMIN'], canEdit: true, canEditMembers: true, groups: ok([]), moreGroups: false, canEditGroups: true },
  '/api/users?': { users: ok([{ id: 'u1', displayName: 'Zoe', userPrincipalName: 'zoe@a.test' }]), nextCursor: null, count: null },
  '/api/groups?': { groups: ok([{ id: 'g1', displayName: 'Sales', mail: null }]), nextCursor: null, capabilities: {} },
};
const importRow = (row: number) => ({ row, userPrincipalName: `p${row}@a.test`, displayName: `P ${row}`, givenName: null, familyName: null, jobTitle: null, department: null, office: null, mobilePhone: null, usageLocation: null, licenses: [], password: null });

describe('a form with changes asks before it closes', () => {
  const group = { id: 'g1', displayName: 'Sales', description: '', mail: null, type: 'SECURITY', membership: 'ASSIGNED', visibility: null, createdAt: null } as unknown as Group;
  const site = { id: 's1', name: 'Team', url: null, owners: ['u1'], storageUsedBytes: 0, storageQuotaBytes: null, externalSharing: null, createdAt: null, lastActivityAt: null, etag: '"1"' };
  const domains = ok([{ name: 'a.test', unicodeName: null, isDefault: true, verified: true }]);
  const nothing = () => undefined;
  const cases: [string, Routes, (onClose: () => void) => ReactNode, string[], string][] = [
    ['a group', {}, (c) => <EditGroupModal group={group} onClose={c} />, [], 'Group name'],
    ['contact information', {}, (c) => <ContactInfoDrawer user={{ id: 'u1', displayName: 'An' } as DirectoryUser} etag="1" onClose={c} />, [], 'Display name'],
    ['a template', { '/api/users/templates': [] }, (c) => <UserTemplatesDrawer writable onClose={c} onUse={nothing} />, ['Add a template'], 'Template name'],
    ['a guest', { '/api/users/guests': ok([]) }, () => <GuestsPage me={me} />, ['Invite guest'], 'Email'],
    ['a resource', { '/api/users?': { users: ok([]), nextCursor: null }, '/api/users/domains': domains, '/api/users/capabilities': { create: yes } }, () => <ResourcesPage me={me} />, ['Add a resource'], 'Display name'],
    ['a new site', { '/api/sites': { sites: ok([]), nextCursor: null, canEdit: true } }, () => <SitesPage />, ['Add a site'], 'Name'],
    ['a site', { '/api/sites': { sites: ok([{ site, owners: [] }]), nextCursor: null, canEdit: true } }, () => <SitesPage />, ['Team'], 'Name'],
    ['a new unit', unitRoutes, () => <OrgUnitsPage me={me} />, ['Add a unit'], 'Name'],
    ['a unit', unitRoutes, () => <OrgUnitsPage me={me} />, ['Branch'], 'Name'],
    ['rows of new users', {}, (c) => <ImportUsers onClose={c} />, ['Add a row'], 'Display name 2'],
  ];

  it.each(cases)('%s', async (_, routes, page, open, label) => {
    serve(routes);
    const closed = vi.fn();
    show(page(closed));
    for (const name of open) await press(name);
    const before = (await box(label)).value;
    await type(label, 'typed@a.test');
    cross();
    await answer('Keep editing');
    expect((await box(label)).value).toBe('typed@a.test');
    expect(closed).not.toHaveBeenCalled();
    cross();
    await answer('Discard');
    // Discarded: closed, and empty when opened again (a page), or handed to whoever opened it.
    if (closed.mock.calls.length === 0) {
      await waitFor(() => expect(screen.queryByLabelText(label)).toBeNull());
      for (const name of open) await press(name);
      expect((await box(label)).value).toBe(before);
    }
    expect(writes).toEqual([]);
  }, 30_000);

  it('the steps for a person who leaves', async () => {
    serve({ '/api/users/u1/offboarding': { userId: 'u1', displayName: 'An', userPrincipalName: 'an@a.test', managerId: null, managerName: null, directory: [{ id: 'block', defaultSelected: false, capability: yes, count: null }], products: [] } });
    const closed = vi.fn();
    show(<OffboardingWizard me={me} userId="u1" onClose={closed} />);
    fireEvent.click(await screen.findByRole('checkbox'));
    cross();
    await answer('Discard');
    expect(closed).toHaveBeenCalledTimes(1);
  }, 30_000);
});

describe('a fresh sign-in on the way to saving a unit', () => {
  const zoe = 'Zoe (zoe@a.test)';
  const back = /typed before signing in again is back/;

  it('brings back the name, the people and the group that were not saved', async () => {
    let answers: unknown = reauth;
    serve({ ...unitRoutes, 'PATCH /api/org-units': () => answers, 'POST /api/org-units': () => answers, 'PUT /api/org-units': () => answers });
    show(<OrgUnitsPage me={me} />);
    await press('Branch');
    await type('Name', 'North');
    await pick('People to add', 'zo', zoe);
    await pick('Find a group', '', 'Sales');
    await press('Save');
    await waitFor(() => expect({ ...sessionStorage }).not.toEqual({}));

    answers = {};
    show(<OrgUnitsPage me={me} />);
    expect((await box('Name')).value).toBe('North');
    expect(screen.getByText(back)).toBeTruthy();
    expect(screen.getByText(zoe)).toBeTruthy();
    expect(screen.getByText('Sales')).toBeTruthy();
    writes = [];
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Add' }));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]!.body).toMatchObject({ add: ['u1'] });
    await press('Add group');
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]!.body).toMatchObject({ add: ['g1'] });
    await press('Save');
    await waitFor(() => expect(writes).toHaveLength(3));
    expect(writes[2]!.body).toMatchObject({ name: 'North' });
    // All saved: nothing left to ask about.
    await waitFor(() => expect(screen.queryByText(back)).toBeNull());
  }, 30_000);

  it('brings back a unit that was being added', async () => {
    serve({ ...unitRoutes, 'POST /api/org-units': reauth });
    show(<OrgUnitsPage me={me} />);
    await press('Add a unit');
    await type('Name', 'South');
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Add a unit' }));
    await waitFor(() => expect({ ...sessionStorage }).not.toEqual({}));
    show(<OrgUnitsPage me={me} />);
    expect((await box('Name')).value).toBe('South');
    expect(screen.getByText(back)).toBeTruthy();
  }, 30_000);
});

describe('taking someone out from their own panel', () => {
  it('asks first, and leaves a dynamic group to its rule', async () => {
    serve({ '/api/groups?': { groups: ok([]), nextCursor: null, capabilities: {} }, 'DELETE /api/groups': {} });
    const groups = [{ id: 'g1', displayName: 'Sales', mail: null, type: 'SECURITY', membership: 'ASSIGNED' }, { id: 'g2', displayName: 'Everyone', mail: null, type: 'SECURITY', membership: 'DYNAMIC' }] as DirectoryGroup[];
    show(<UserGroupsDialog userId="u1" userName="An" groups={groups} onClose={() => undefined} />);
    await press('Remove from Sales');
    expect(screen.queryByRole('button', { name: 'Remove from Everyone' })).toBeNull();
    expect(await screen.findByText('Remove An from Sales?')).toBeTruthy();
    expect(writes).toEqual([]);
    fireEvent.click(within(screen.getByRole('tooltip')).getByRole('button', { name: 'Remove' }));
    await waitFor(() => expect(writes).toHaveLength(1));
  }, 30_000);

  it('asks before an admin role is taken away', async () => {
    serve({ '/api/roles': { roles: [], myRoles: [], assign: yes, scopeByOrgUnit: yes, productRoles: ok([]), globalAdmins: ok([]) }, 'DELETE /api/roles': {} });
    show(<UserRolesDialog userId="u1" userName="An" held={[{ id: 'a1', role: 'HELPDESK_ADMIN', scope: 'TENANT' }]} notice={null} onLeave={() => undefined} onClose={() => undefined} />);
    await press(/^Remove the role/);
    expect(await screen.findByRole('tooltip')).toBeTruthy();
    expect(writes).toEqual([]);
    fireEvent.click(within(screen.getByRole('tooltip')).getByRole('button', { name: 'Remove' }));
    await waitFor(() => expect(writes).toHaveLength(1));
  }, 30_000);

  it('names the group a role comes from and offers no removal of it', async () => {
    const people = [{ assignmentId: 'a1', type: 'user', id: 'u1', name: 'ann', scope: 'TENANT', via: 'Night shift' }, { assignmentId: 'a2', type: 'group', id: 'g1', name: 'Night shift', scope: 'TENANT' }];
    serve({ '/api/roles': { roles: [{ code: 'HELPDESK_ADMIN', displayName: null, description: null, privileged: false, permissions: [], holders: ok(people) }], myRoles: [], assign: yes, scopeByOrgUnit: yes, productRoles: ok([]), globalAdmins: ok([]) } });
    const { unmount } = show(<UserRolesDialog userId="u1" userName="An" held={[{ id: 'a1', role: 'HELPDESK_ADMIN', scope: 'TENANT', groupId: 'g1', groupName: 'Night shift' }]} notice={null} onLeave={() => undefined} onClose={() => undefined} />);
    expect(await screen.findByText('through Night shift')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /^Remove the role/ })).toBeNull();
    unmount();
    show(<RolesPage />);
    await press('Helpdesk administrator');
    fireEvent.click(await screen.findByRole('tab', { name: 'Assigned' }));
    expect(await screen.findByRole('button', { name: 'Remove Night shift' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: /^Remove ann/ })).toBeNull();
  }, 30_000);

  it("offers no removal of an application in a role's panel", async () => {
    const holder = (id: string, kind: string) => ({ assignmentId: id, type: kind, id, name: id, scope: 'TENANT' });
    serve({ '/api/roles': { roles: [{ code: 'HELPDESK_ADMIN', displayName: null, description: null, privileged: false, permissions: [], holders: ok([holder('ann', 'user'), holder('app', 'application')]) }], myRoles: [], assign: yes, scopeByOrgUnit: yes, productRoles: ok([]), globalAdmins: ok([]) } });
    show(<RolesPage />);
    await press('Helpdesk administrator');
    fireEvent.click(await screen.findByRole('tab', { name: 'Assigned' }));
    const panel = within(screen.getByRole('dialog'));
    await panel.findByText('app');
    expect(panel.getAllByRole('button', { name: /ann/ })).toHaveLength(1);
    expect(panel.queryByRole('button', { name: /app\b/ })).toBeNull();
  }, 30_000);
});

describe('people picked in the list', () => {
  const row = (id: string, displayName: string) => ({ id, displayName, userPrincipalName: `${id}@a.test`, mail: null, accountType: 'MEMBER', resourceKind: null, accountEnabled: true, status: 'ACTIVE', licenses: [], jobTitle: null, department: null, office: null, createdAt: null, lastSignInAt: null });
  const list = (...rows: unknown[]) => ({ users: ok(rows), nextCursor: null, count: rows.length });

  it('no longer count someone who has left the list', async () => {
    let users = list(row('u1', 'An'), row('u2', 'Binh'));
    serve({ '/api/users?': () => users });
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    client.setQueryData(meKey, me);
    render(<App><QueryClientProvider client={client}><MemoryRouter><UsersPage me={me} /></MemoryRouter></QueryClientProvider></App>);
    await screen.findByText('An');
    fireEvent.click(screen.getAllByRole('checkbox').at(-1)!);
    fireEvent.click(screen.getAllByRole('checkbox').at(-2)!);
    await screen.findByRole('button', { name: /^2 selected/ });
    users = list(row('u1', 'An'));
    await act(() => client.invalidateQueries());
    await screen.findByRole('button', { name: /^1 selected/ });
  }, 30_000);

  it('are still the ones whose password is reset after a fresh sign-in, by name', async () => {
    let result: unknown = reauth;
    serve({ '/api/users?': list(row('u1', 'An'), row('u2', 'Binh')), 'POST /api/users/reset-passwords': () => result });
    show(<UsersPage me={me} />);
    await screen.findByText('Binh');
    fireEvent.click(screen.getAllByRole('checkbox').at(-1)!);
    // The commands for the people chosen take the place of the list's own.
    fireEvent.click(await screen.findByRole('button', { name: /Reset password$/ }));
    expect(screen.queryByRole('button', { name: 'Add a user' })).toBeNull();
    fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Reset password' }));
    await waitFor(() => expect({ ...sessionStorage }).not.toEqual({}));
    result = [];
    show(<UsersPage me={me} />);
    const dialog = within(await screen.findByRole('dialog'));
    expect(dialog.getByText('Binh')).toBeTruthy();
    fireEvent.click(dialog.getByRole('button', { name: 'Reset password' }));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]!.body).toMatchObject({ userIds: ['u2'] });
  }, 30_000);
});

describe('what the admin sees', () => {
  it('shows the page of the import table a row was added to', async () => {
    serve({ 'POST /api/users/import/validate': { rows: Array.from({ length: 20 }, (_, i) => importRow(i + 2)), issues: [] } });
    show(<ImportUsers onClose={() => undefined} />);
    fireEvent.change(document.querySelector('input[type=file]')!, { target: { files: [new File(['a,b'], 'u.csv', { type: 'text/csv' })] } });
    await box('Display name 2');
    await press('Add a row');
    expect(await box('Display name 22')).toBeTruthy();
  }, 30_000);

  it('names the column of a contact that was refused', async () => {
    serve({});
    show(<ContactImport open onClose={() => undefined} run={() => Promise.resolve({ added: 0, failed: 1, rows: [{ row: 2, email: 'x@a.test', ok: false, code: 'required', field: 'familyName' }] } as never)} />);
    fireEvent.change(await box('CSV file'), { target: { files: [new File(['a,b'], 'c.csv', { type: 'text/csv' })] } });
    await press('Add contacts');
    expect(await screen.findByText(/\(Last name\)/)).toBeTruthy();
  }, 30_000);

  const detail = (user: object, roles: unknown[] = []) => ({ user: { id: 'u1', userPrincipalName: 'x@a.test', accountEnabled: true, roles: [], emails: [], ...user }, eTag: '1', manager: ok(null), directReports: ok([]), groups: ok([]), licenses: ok([]), roles: ok(roles), signIns: ok([]), products: [] });

  it('tells a role for one unit from the same role for everyone', async () => {
    serve({ '/api/users/u1': detail({ displayName: 'An', accountType: 'MEMBER' }, [{ id: 'a', role: 'HELPDESK_ADMIN', scope: 'TENANT' }, { id: 'b', role: 'HELPDESK_ADMIN', scope: 'ORG_UNIT' }]) });
    show(<UserPanel me={me} id="u1" onClose={() => undefined} />);
    expect(await screen.findByText('Helpdesk administrator, Helpdesk administrator (Administrative unit)')).toBeTruthy();
  }, 30_000);

  it('says nothing about sign-in for a room, takes whole seats only, and says when nothing changed', async () => {
    serve({ '/api/users/u1': detail({ displayName: 'Room', accountType: 'RESOURCE', resource: { kind: 'ROOM', capacity: 6, location: null } }), 'PATCH /api/users/u1': {} });
    show(<UserPanel me={me} id="u1" onClose={() => undefined} />);
    const seats = await box('Capacity');
    expect(screen.queryByText('Sign-in allowed')).toBeNull();
    await press('Save details');
    expect(await screen.findByText(i18n.t('error.no_changes'))).toBeTruthy();
    fireEvent.change(seats, { target: { value: '3.6' } });
    fireEvent.blur(seats);
    await press('Save details');
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]!.body).toMatchObject({ capacity: 4 });
  }, 30_000);

  it('says at the field that a room keeps a capacity, instead of saving the rest and ignoring the cleared one', async () => {
    serve({ '/api/users/u1': detail({ displayName: 'Room', accountType: 'RESOURCE', resource: { kind: 'ROOM', capacity: 6, location: null } }), 'PATCH /api/users/u1': {} });
    show(<UserPanel me={me} id="u1" onClose={() => undefined} />);
    await type('Capacity', '');
    await type('Location', 'Floor 2');
    await press('Save details');
    expect(await screen.findByText(i18n.t('resources.capacityKept', { now: 6 }))).toBeTruthy();
    expect(writes).toHaveLength(0);
    await type('Capacity', '8');
    await press('Save details');
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]!.body).toMatchObject({ capacity: 8, location: 'Floor 2' });
  }, 30_000);

  it('lets a room that never had a capacity stay without one', async () => {
    serve({ '/api/users/u1': detail({ displayName: 'Room', accountType: 'RESOURCE', resource: { kind: 'ROOM', capacity: null, location: null } }), 'PATCH /api/users/u1': {} });
    show(<UserPanel me={me} id="u1" onClose={() => undefined} />);
    await type('Location', 'Floor 2');
    await press('Save details');
    await waitFor(() => expect(writes).toHaveLength(1));
  }, 30_000);
});
