import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { App } from 'antd';
import type { ReactElement } from 'react';
import { MemoryRouter, Route, Routes, useNavigate } from 'react-router-dom';
import type { Group, GroupPolicy } from '../api/groups';
import type { Me } from '../api/me';
import { groupChanges, groupFormValues, groupPolicyBody, quotaChange, quotaInGb, validAccountName, validGroupMailName } from '../lib/groupForms';
import { GroupPoliciesPage } from '../modules/groups/GroupPoliciesPage';
import { GroupsPage } from '../modules/groups/GroupsPage';
import { ResourcesPage } from '../modules/groups/ResourcesPage';
import { OrgUnitsPage } from '../modules/roles/OrgUnitsPage';
import { OwnerlessPolicyCard } from '../modules/groups/OwnerlessPolicyCard';
import { SitesPage } from '../modules/groups/SitesPage';
import { RolesPage } from '../modules/roles/RolesPage';
import '../i18n';

const ok = <T,>(value: T) => ({ ok: true, state: 'Ok', system: 'ID', value });
const yes = { available: true, awaitingRequest: null };
const me = { locale: 'en', timeZone: 'UTC', permissions: ['GroupsRead', 'GroupsWrite', 'ResourcesWrite', 'RolesRead', 'RolesWrite'], prefs: {}, units: [] } as unknown as Me;

const group = { id: 'g1', displayName: 'Sales', description: 'Old', mail: 'sales@acme.test', type: 'DISTRIBUTION', membership: 'ASSIGNED', visibility: null, createdAt: null } as Group;
const capabilities = { create: yes, edit: yes, delete: yes, restore: yes, members: yes, owners: yes, licenses: yes };

const policy: GroupPolicy = {
  naming: { prefix: '', suffix: '', blockedWords: [] },
  expiration: { enabled: false, days: 365, appliesTo: 'ALL', groupIds: [], since: null },
};

type Answer = { status?: number; body: unknown };
let answers: [RegExp, Answer][];
const sent: { method: string; url: string; body: unknown }[] = [];

function show(ui: ReactElement, path = '/') {
  return render(
    <App>
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter initialEntries={[path]}>{ui}</MemoryRouter>
      </QueryClientProvider>
    </App>,
  );
}

beforeAll(() => {
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
});
beforeEach(() => {
  sent.length = 0;
  answers = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation((url, init) => {
    const method = init?.method ?? 'GET';
    if (method !== 'GET') sent.push({ method, url: String(url), body: init?.body ? JSON.parse(String(init.body)) : undefined });
    const a = answers.find(([p]) => p.test(`${method} ${String(url)}`))?.[1] ?? { status: 500, body: { code: 'http_500' } };
    return Promise.resolve(new Response(JSON.stringify(a.body), { status: a.status ?? 200 }));
  });
});
afterEach(() => vi.restoreAllMocks());

describe('group form rules', () => {
  it('refuses the addresses the server refuses', () => {
    expect(['sales', 'a', '_ops', 'a.b-c'].every(validGroupMailName)).toBe(true);
    expect(['sales.', '.sales', 'a b', 'a@b', 'a'.repeat(65)].some(validGroupMailName)).toBe(false);
    expect(['room1', "o'neil", 'a+b', 'a'.repeat(64)].every(validAccountName)).toBe(true);
    expect(['room.', '-room', 'ro..om', 'phòng', 'a b', 'a'.repeat(65)].some(validAccountName)).toBe(false);
  });

  it('sends only what changed, and both halves of an address together', () => {
    const opened = groupFormValues(group);
    expect(groupChanges(opened, { ...opened })).toEqual({});
    expect(groupChanges(opened, { ...opened, description: ' New ' })).toEqual({ description: 'New' });
    expect(groupChanges(opened, { ...opened, description: '' })).toEqual({ description: '' });
    expect(groupChanges(opened, { ...opened, domain: 'other.test' })).toEqual({ mailLocalPart: 'sales', domain: 'other.test' });
  });

  it('keeps the saved expiry while it is off', () => {
    const saved = { ...policy, expiration: { ...policy.expiration, days: 180, appliesTo: 'GROUPS' as const, groupIds: ['g1'] } };
    const off = { prefix: 'A-', suffix: '', blockedWords: [], enabled: false } as unknown as Parameters<typeof groupPolicyBody>[0];
    expect(groupPolicyBody(off, saved).expiration).toEqual({ enabled: false, days: 180, appliesTo: 'GROUPS', groupIds: ['g1'] });
    expect(groupPolicyBody({ ...off, enabled: true, days: 90, appliesTo: 'ALL', groupIds: ['g1'] }, saved).expiration).toEqual({ enabled: true, days: 90, appliesTo: 'ALL', groupIds: [] });
  });

  it('does not change a storage limit the admin did not touch', () => {
    const odd = 1_234_567_890;
    expect(quotaChange(quotaInGb(odd), odd)).toBeUndefined();
    expect(quotaChange(2, odd)).toBe(2 * 1024 ** 3);
    expect(quotaChange(null, odd)).toBeUndefined();
  });
});

describe('group and unit pages', () => {
  it('saves a naming policy while expiry is off', async () => {
    const dto = { policy: ok(policy), eTag: '"1"', canEdit: true };
    answers = [
      [/^(GET|PUT) \/api\/groups\/policy$/, { body: dto }],
      [/^GET \/api\/me/, { body: me }],
    ];
    show(<GroupPoliciesPage />);
    fireEvent.change(await screen.findByLabelText('Prefix'), { target: { value: 'HR-' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0]!.body).toMatchObject({ naming: { prefix: 'HR-' }, expiration: { enabled: false, days: 365, appliesTo: 'ALL', groupIds: [] } });
  }, 30_000);

  it('says so when the policy did not load', async () => {
    show(<GroupPoliciesPage />);
    expect((await screen.findAllByRole('button', { name: 'Try again' })).length).toBeGreaterThan(0);
    expect(screen.getByRole('alert')).toBeTruthy();
  }, 30_000);

  it('asks before an owner is removed, and exports what the list shows', async () => {
    answers = [
      [/^GET \/api\/groups\?/, { body: { groups: ok([group]), nextCursor: null, capabilities } }],
      [/^GET \/api\/groups\/g1$/, { body: { group, members: ok([]), membersNextCursor: null, owners: ok([{ type: 'user', id: 'u1', displayName: 'Ann', mail: null }]), licenses: ok([]), capabilities, orgUnitName: null } }],
      [/^GET \/api\/groups\/g1\/expiration/, { body: ok({ covered: false, expiresAt: null }) }],
      [/^DELETE /, { status: 200, body: {} }],
    ];
    show(
      <Routes>
        <Route path="/groups/:id" element={<GroupsPage me={me} />} />
      </Routes>,
      '/groups/g1',
    );
    expect(screen.getByRole('link', { name: /Export/ })).toBeTruthy();
    fireEvent.click(screen.getByRole('switch', { name: 'Only groups without an owner' }));
    expect(screen.getByRole('link', { name: /Export/ }).getAttribute('href')).toContain('ownerless=true');

    fireEvent.click(await screen.findByRole('button', { name: 'View owners and members' }).catch(() => screen.getByRole('tab', { name: 'Members' })));
    fireEvent.click(await screen.findByRole('button', { name: 'Remove Ann' }));
    const ask = await screen.findByRole('tooltip');
    expect(sent).toHaveLength(0);
    fireEvent.click(within(ask).getByRole('button', { name: 'Remove' }));
    await waitFor(() => expect(sent.map((s) => `${s.method} ${s.url}`)).toEqual(['DELETE /api/groups/g1/owners/u1']));
  }, 30_000);

  it('turns the pages of a large group and shows members after the first page', async () => {
    const page = (name: string, next: string | null) => ({ body: { group, members: ok([{ type: 'user', id: name, displayName: name, mail: null }]), membersNextCursor: next, owners: ok([]), licenses: ok([]), capabilities, orgUnitName: null } });
    answers = [
      [/^GET \/api\/groups\?/, { body: { groups: ok([group]), nextCursor: null, capabilities } }],
      [/^GET \/api\/groups\/g1\?membersCursor=c%2F2$/, page('Zoe', null)],
      [/^GET \/api\/groups\/g1$/, page('Ann', 'c/2')],
    ];
    show(
      <Routes>
        <Route path="/groups/:id" element={<GroupsPage me={me} />} />
      </Routes>,
      '/groups/g1',
    );
    fireEvent.click(await screen.findByRole('button', { name: 'View owners and members' }).catch(() => screen.getByRole('tab', { name: 'Members' })));
    await screen.findByText('Ann');
    const dialog = screen.getByRole('dialog');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Next' }));
    await screen.findByText('Zoe');
    expect(within(dialog).queryByText('Ann')).toBeNull();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Previous' }));
    await screen.findByText('Ann');
  }, 30_000);

  it('starts the shared mailboxes on their first page after paging the rooms', async () => {
    const page = (nextCursor: string | null) => ({ body: { users: ok([]), nextCursor } });
    answers = [
      [/view=rooms/, page('c2')],
      [/view=sharedMailboxes/, page(null)],
      [/domains/, { body: ok([]) }],
      [/capabilities/, { body: {} }],
    ];
    const Go = () => {
      const go = useNavigate();
      return <button onClick={() => go('/mail')}>go</button>;
    };
    show(
      <>
        <Go />
        <Routes>
          <Route path="/rooms" element={<ResourcesPage me={me} />} />
          <Route path="/mail" element={<ResourcesPage me={me} view="sharedMailboxes" />} />
        </Routes>
      </>,
      '/rooms',
    );
    const next = () => screen.getByRole('button', { name: 'Next' }) as HTMLButtonElement;
    const previous = () => screen.getByRole('button', { name: 'Previous' }) as HTMLButtonElement;
    await waitFor(() => expect(next().disabled).toBe(false));
    fireEvent.click(next());
    await waitFor(() => expect(previous().disabled).toBe(false));
    fireEvent.click(screen.getByText('go'));
    await screen.findByRole('heading', { name: 'Shared mailboxes' });
    expect(previous().disabled).toBe(true);
    expect(vi.mocked(fetch).mock.calls.map(([u]) => String(u)).filter((u) => u.includes('sharedMailboxes') && u.includes('cursor='))).toEqual([]);
  }, 30_000);

  it('shows the error in the drawer of a unit that did not load', async () => {
    answers = [[/^GET \/api\/org-units$/, { body: { units: ok([{ id: 'o1', parentId: null, name: 'Branch', path: 'Branch' }]), canEdit: true } }]];
    show(<OrgUnitsPage me={me} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Branch' }));
    const drawer = await screen.findByRole('dialog');
    expect(await within(drawer).findByRole('alert')).toBeTruthy();
    expect(within(drawer).getByRole('button', { name: 'Try again' })).toBeTruthy();
  }, 30_000);

  it('does not email with settings that are typed but not saved', async () => {
    answers = [
      [/ownerless-policy$/, { body: { membersToNotify: 2, note: null, weeks: 0, lastNotifiedAt: null, lastGroups: 0, canEdit: true, emailEnabled: true } }],
      [/^GET \/api\/me/, { body: me }],
    ];
    show(<OwnerlessPolicyCard />);
    const notify = (await screen.findByRole('button', { name: 'Email members now' })) as HTMLButtonElement;
    await waitFor(() => expect(notify.disabled).toBe(false));
    fireEvent.change(screen.getByLabelText('Note from the admins (optional)'), { target: { value: 'Please' } });
    await waitFor(() => expect(notify.disabled).toBe(true));
  }, 30_000);

  it('marks a role given for one unit, and offers no removal the server refuses', async () => {
    const holder = (id: string, type: string, scope: string) => ({ assignmentId: id, type, id, name: id, scope });
    answers = [
      [
        /^GET \/api\/roles$/,
        {
          body: {
            roles: [{ code: 'HELPDESK_ADMIN', displayName: null, description: null, privileged: false, permissions: [], holders: ok([holder('ann', 'user', 'ORG_UNIT'), holder('bob', 'user', 'TENANT')]) }],
            myRoles: [],
            assign: yes,
            scopeByOrgUnit: yes,
            productRoles: ok([{ product: 'MAIL', resource: null, resourceId: 'r', code: 'X', displayName: 'Mail role', description: null, assignableTo: ['USER'], holders: ok([holder('app', 'application', 'TENANT'), holder('cat', 'user', 'TENANT')]) }]),
            globalAdmins: ok([]),
          },
        },
      ],
    ];
    show(<RolesPage />);
    expect(await screen.findByText('ann (Administrative unit)')).toBeTruthy();
    expect(screen.getByText('bob')).toBeTruthy();
    fireEvent.click(screen.getByText('Product roles'));
    expect(await screen.findByLabelText('Take Mail role away from cat?')).toBeTruthy();
    expect(screen.queryByLabelText('Take Mail role away from app?')).toBeNull();
  }, 30_000);

  it('a site of a group shows its owners and leads to the group; it cannot be deleted by itself', async () => {
    const site = { id: 's1', name: 'Team', url: null, owners: ['u1'], storageUsedBytes: 0, storageQuotaBytes: null, externalSharing: null, createdAt: null, lastActivityAt: null, etag: '"1"', groupId: 'g1' };
    answers = [
      [/^GET \/api\/sites/, { body: { sites: ok([{ site, owners: [{ id: 'u1', displayName: 'Ann', userPrincipalName: null }] }]), nextCursor: null, canEdit: true, adminCenterUrl: null } }],
      [/^PATCH /, { body: { site: { ...site, name: 'Team 2' }, owners: [] } }],
    ];
    show(<SitesPage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Team' }));
    const drawer = await screen.findByRole('dialog');
    expect(within(drawer).getByRole('link', { name: 'Open the group' }).getAttribute('href')).toBe('/groups/g1');
    expect(within(drawer).getByText('Ann')).toBeTruthy();
    expect(within(drawer).queryByRole('button', { name: 'Delete' })).toBeNull();
    fireEvent.change(within(drawer).getByLabelText('Name'), { target: { value: 'Team 2' } });
    fireEvent.click(within(drawer).getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(sent[0]?.body).toEqual({ name: 'Team 2' }));
  }, 30_000);

  it('reads the sites again after a refused save, so the next try has the latest version', async () => {
    const site = { id: 's1', name: 'Team', url: null, owners: ['u1'], storageUsedBytes: 0, storageQuotaBytes: 1_234_567_890, externalSharing: null, createdAt: null, lastActivityAt: null, etag: '"1"' };
    answers = [
      [/^GET \/api\/sites/, { body: { sites: ok([{ site, owners: [{ id: 'u1', displayName: 'Ann', userPrincipalName: null }] }]), nextCursor: null, canEdit: true, adminCenterUrl: null } }],
      [/^PATCH /, { status: 412, body: { code: 'etag_mismatch' } }],
    ];
    show(<SitesPage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Team' }));
    const drawer = await screen.findByRole('dialog');
    fireEvent.change(within(drawer).getByLabelText('Name'), { target: { value: 'Team 2' } });
    const lists = () => vi.mocked(fetch).mock.calls.filter(([, i]) => (i?.method ?? 'GET') === 'GET').length;
    const before = lists();
    fireEvent.click(within(drawer).getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(lists()).toBe(before + 1));
    expect(sent[0]!.body).toEqual({ name: 'Team 2' });
  }, 30_000);
});
