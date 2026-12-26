import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { App, ConfigProvider } from 'antd';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import type { Me } from '../api/me';
import { HelpPanel } from '../components/HelpPanel';
import i18n from '../i18n';
import { GroupsPage } from '../modules/groups/GroupsPage';
import { OperatorIncidentsPage, OperatorPostsPage } from '../modules/operator/OperatorPages';
import { OrgMessageEditor } from '../modules/reports/OrgMessageEditor';
import { DomainsPage } from '../modules/setup/DomainsPage';
import { SupportPage } from '../modules/support/SupportPage';
import { SupportThread } from '../modules/support/SupportThread';
import { AddUserWizard } from '../modules/users/AddUserWizard';
import { UserPanel } from '../modules/users/UserPanel';
import { UsersPage } from '../modules/users/UsersPage';

const me = {
  sub: 'me', displayName: 'Admin', email: 'a@b.test', locale: 'en', timeZone: 'UTC', units: [],
  permissions: ['UsersRead', 'UsersWrite', 'GroupsRead', 'GroupsWrite', 'SupportRead', 'SupportWrite', 'DomainsRead', 'DomainsWrite'],
} as unknown as Me;
const ok = (value: unknown) => ({ ok: true, state: 'Ok', system: 'ID', value });
const yes = { available: true, awaitingRequest: null };
const writes: { url: string; method: string; body: unknown }[] = [];

/** Reads answer by the longest path that fits; writes are kept and succeed. */
function serve(routes: Record<string, unknown> = {}) {
  vi.spyOn(globalThis, 'fetch').mockImplementation((input, init) => {
    const url = String(input);
    if (init?.method && init.method !== 'GET') {
      writes.push({ url, method: init.method, body: init.body ? JSON.parse(String(init.body)) : undefined });
      return Promise.resolve(new Response('{}', { status: 200 }));
    }
    const hit = Object.keys(routes).filter((k) => url.startsWith(k)).sort((a, b) => b.length - a.length)[0];
    return Promise.resolve(hit ? new Response(JSON.stringify(routes[hit]), { status: 200 }) : new Response('{"code":"http_500"}', { status: 500 }));
  });
}

let address = '';
function Address() {
  const l = useLocation();
  address = l.pathname + l.search;
  return null;
}
const show = (ui: ReactNode, path = '/') =>
  render(
    <ConfigProvider theme={{ token: { motion: false } }}>
      <App>
        <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
          <MemoryRouter initialEntries={[path]}>
            <Address />
            {ui}
          </MemoryRouter>
        </QueryClientProvider>
      </App>
    </ConfigProvider>,
  );

const drawer = () => document.querySelector('.ant-drawer-open');
const escape = () => fireEvent.keyDown(window, { key: 'Escape' });
const outside = () => fireEvent.click(document.querySelector('.ant-drawer-mask')!);
const type = (label: string, value: string) => fireEvent.change(within(drawer() as HTMLElement).getByLabelText(label), { target: { value } });
const text = (label: string) => within(drawer() as HTMLElement).getByLabelText<HTMLInputElement>(label).value;
const titled = (title: string) => screen.queryByRole('dialog', { name: title });
const question = (title: string) => screen.findByRole('dialog', { name: title });
const answer = async (title: string, button: string) => fireEvent.click(within(await question(title)).getByRole('button', { name: button }));

beforeAll(async () => {
  // In 'test' antd gives every popup the same id: names mix up and Escape no longer reaches only the one on top.
  vi.stubEnv('NODE_ENV', 'development');
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  globalThis.ResizeObserver ??= class {
    observe() {}
    unobserve() {}
    disconnect() {}
  };
  await i18n.changeLanguage('en');
});
beforeEach(() => {
  writes.length = 0;
});
afterAll(() => {
  vi.unstubAllEnvs();
});
afterEach(async () => {
  cleanup();
  // The question lives outside the page's tree; let it go before the next test.
  await act(() => new Promise((r) => setTimeout(r, 0)));
  vi.restoreAllMocks();
});

describe('typed text in a drawer', () => {
  const discard = 'Discard your changes?';
  const forms: [string, () => ReactNode, string | null, string][] = [
    ['support request', () => <SupportPage me={me} />, 'New request', 'Title'],
    ['operator post', () => <OperatorPostsPage me={me} />, 'New post', 'Title (English)'],
    ['operator incident', () => <OperatorIncidentsPage me={me} />, 'New incident', 'Title (English)'],
  ];

  it.each(forms)('is kept until the admin agrees to discard it: %s', async (_, page, open, label) => {
    serve({ '/api/support/requests': [], '/api/operator/posts': [], '/api/operator/incidents': { open: [], history: [] } });
    show(page());
    fireEvent.click(await screen.findByRole('button', { name: new RegExp(`${open}$`) }));
    await waitFor(() => expect(drawer()).not.toBeNull());
    type(label, 'Typed for a long time');
    escape();
    await question(discard);
    // Escape on the question answers the question alone.
    escape();
    await waitFor(() => expect(titled(discard)).toBeNull());
    await new Promise((r) => setTimeout(r, 50));
    expect(titled(discard)).toBeNull();
    escape();
    await answer(discard, 'Keep editing');
    expect(text(label)).toBe('Typed for a long time');
    await waitFor(() => expect(titled(discard)).toBeNull());
    fireEvent.click(drawer()!.querySelector('.ant-drawer-close')!);
    await answer(discard, 'Discard');
    await waitFor(() => expect(drawer()).toBeNull());
    // Discarded means gone: the next form is empty.
    fireEvent.click(screen.getByRole('button', { name: new RegExp(`${open}$`) }));
    await waitFor(() => expect(drawer()).not.toBeNull());
    expect(text(label)).toBe('');
    escape();
    await waitFor(() => expect(drawer()).toBeNull());
    expect(writes).toEqual([]);
  }, 30_000);

  it('is a reply to support: asks until it is sent or emptied', async () => {
    const request = { id: 'r1', number: 'SR-1', title: 'Mail', description: 'x', service: 'MAIL', kind: 'Question', severity: 'C', status: 'New', contact: { name: 'A', email: 'a@b.test' }, createdAt: '2026-12-26T00:00:00Z', attachments: [], messages: [], nudge: null };
    serve({ '/api/support/requests/r1': request });
    const closed = vi.fn();
    show(<SupportThread me={me} id="r1" operator={false} onClose={closed} />);
    await screen.findByLabelText('Write a reply');
    type('Write a reply', 'It started on Monday');
    escape();
    await answer(discard, 'Keep editing');
    await waitFor(() => expect(titled(discard)).toBeNull());
    expect(text('Write a reply')).toBe('It started on Monday');
    expect(closed).not.toHaveBeenCalled();
    type('Write a reply', '');
    outside();
    expect(closed).toHaveBeenCalledTimes(1);
    type('Write a reply', 'Again');
    fireEvent.click(screen.getByRole('button', { name: 'Send' }));
    await waitFor(() => expect(text('Write a reply')).toBe(''));
    outside();
    expect(closed).toHaveBeenCalledTimes(2);
    expect(titled(discard)).toBeNull();
  }, 30_000);

  it.each([
    ['/users', () => <UsersPage me={me} />, 'Add a user', 'Display name'],
    ['/groups', () => <GroupsPage me={me} />, 'Add a group', 'Group name'],
  ])('is asked about in the steps of %s, not when nothing was typed', async (path, page, title, label) => {
    serve({ '/api/users/domains': ok([{ name: 'b.test', unicodeName: null, isDefault: true, verified: true }]) });
    show(page(), `${path}?add=1`);
    await question(title);
    escape();
    await waitFor(() => expect(titled(title)).toBeNull());
    fireEvent.click(screen.getAllByRole('button', { name: new RegExp(`${title}$`) })[0]!);
    await question(title);
    type(label, 'Typed');
    escape();
    await answer(discard, 'Keep editing');
    await waitFor(() => expect(titled(discard)).toBeNull());
    expect(text(label)).toBe('Typed');
    fireEvent.click(drawer()!.querySelector('.ant-drawer-close')!);
    await answer(discard, 'Discard');
    await waitFor(() => expect(titled(title)).toBeNull());
    expect(writes).toEqual([]);
  }, 30_000);

  it('is no longer asked about once the person was added, even when the question was open', async () => {
    serve({
      '/api/users/domains': ok([{ name: 'b.test', unicodeName: null, isDefault: true, verified: true }]),
      '/api/users/license-options': { options: [], seats: ok([]) },
      '/api/users/capabilities': { setPassword: yes, roles: yes },
      '/api/users/u1/provisioning': [],
    });
    const reads = vi.mocked(fetch).getMockImplementation()!;
    let finish!: () => void;
    vi.mocked(fetch).mockImplementation((input, init) =>
      init?.method === 'POST'
        ? new Promise((r) => {
            finish = () => r(new Response(JSON.stringify({ user: { id: 'u1', displayName: 'An', userPrincipalName: 'an@b.test' }, steps: [], provisioningProducts: [], password: 'shown-once' }), { status: 200 }));
          })
        : reads(input, init),
    );
    const closed = vi.fn();
    show(<AddUserWizard me={me} onClose={closed} onOpenUser={() => undefined} />);
    const press = async (name: string) => fireEvent.click(await screen.findByRole('button', { name: new RegExp(`${name}$`) }));
    await waitFor(() => expect(screen.getByRole<HTMLButtonElement>('button', { name: /Next$/ }).disabled).toBe(false));
    type('Display name', 'An');
    type('User name', 'an');
    await press('Next');
    await screen.findByText(/Choose the products/);
    await press('Next');
    await screen.findByLabelText('Job title');
    await press('Next');
    await press('Finish adding');
    await waitFor(() => expect(finish).toBeTruthy());
    escape();
    await question(discard);
    finish();
    await screen.findByText('shown-once');
    await waitFor(() => expect(titled(discard)).toBeNull());
    expect(closed).not.toHaveBeenCalled();
    fireEvent.click(drawer()!.querySelector('.ant-drawer-close')!);
    expect(closed).toHaveBeenCalledTimes(1);
  }, 30_000);

  it('asks in the message editor on an outside click and on Cancel, not when nothing was typed', async () => {
    serve();
    const closed = vi.fn();
    show(<OrgMessageEditor timeZone="UTC" products={[]} canApprove busy={false} onClose={closed} onSave={() => undefined} />);
    outside();
    expect(closed).toHaveBeenCalledTimes(1);
    type('Title (English)', 'Hello');
    outside();
    await answer(discard, 'Keep editing');
    await waitFor(() => expect(titled(discard)).toBeNull());
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    await answer(discard, 'Discard');
    await waitFor(() => expect(closed).toHaveBeenCalledTimes(2));
  }, 30_000);

  it('keeps a request typed in the help panel while looking for an article, and asks before closing', async () => {
    serve();
    show(<HelpPanel me={me} />);
    fireEvent.click(screen.getByRole('button', { name: 'Help & support' }));
    fireEvent.click(await screen.findByRole('button', { name: 'New request' }));
    type('Title', 'Cannot sign in');
    fireEvent.click(screen.getByText('Find help', { selector: '.ant-segmented-item-label' }));
    outside();
    await answer(discard, 'Keep editing');
    fireEvent.click(screen.getByText('New request', { selector: '.ant-segmented-item-label' }));
    expect(text('Title')).toBe('Cannot sign in');
  }, 30_000);
});

describe('changes that reach many people', () => {
  it('publishes an incident only after a confirmation that says who sees it', async () => {
    serve({ '/api/operator/incidents': { open: [], history: [] } });
    show(<OperatorIncidentsPage me={me} />);
    fireEvent.click(await screen.findByRole('button', { name: /New incident$/ }));
    await waitFor(() => expect(drawer()).not.toBeNull());
    type('Title (English)', 'Slow mail');
    type('User impact (English)', 'Late');
    fireEvent.click(within(drawer() as HTMLElement).getByRole('button', { name: 'Publish' }));
    expect((await question('Publish “Slow mail”?')).textContent).toContain('Every organization');
    expect(writes).toEqual([]);
    await answer('Publish “Slow mail”?', 'Publish');
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]!.body).toMatchObject({ title: { en: 'Slow mail' }, affectedTenants: null });
    await waitFor(() => expect(drawer()).toBeNull());
  }, 30_000);

  it('blocks one person only after a confirmation', async () => {
    const user = { id: 'u1', displayName: 'Lan', userPrincipalName: 'lan@b.test', accountEnabled: true, accountType: 'MEMBER', roles: [], emails: [] };
    serve({ '/api/users/u1': { user, manager: ok(null), directReports: ok([]), groups: ok([]), roles: ok([]), licenses: ok([]), products: [], signIns: ok([]) }, '/api/users/capabilities': Object.fromEntries(['create', 'update', 'block', 'unblock', 'delete', 'resetPassword', 'revokeSessions', 'resetMfa', 'changeUpn', 'aliases'].map((k) => [k, yes])) });
    show(<UserPanel me={me} id="u1" onClose={() => undefined} />);
    const block = await screen.findByRole<HTMLButtonElement>('button', { name: /Block sign-in$/ });
    await waitFor(() => expect(block.disabled).toBe(false));
    fireEvent.click(block);
    await question('Block sign-in for Lan?');
    expect(writes).toEqual([]);
    await answer('Block sign-in for Lan?', 'Block sign-in');
    await waitFor(() => expect(writes.map((w) => w.url)).toEqual(['/api/users/u1/block']));
  }, 30_000);

  it.each([[true], [false]])("asks before a domain's email goes off, not when it goes on (on now: %s)", async (on) => {
    const domain = { name: 'b.test', unicodeName: 'b.test', verified: true, isDefault: false, supportedServices: on ? ['email'] : [] };
    serve({
      '/api/domains': { domains: ok([domain]), platform: null, capabilities: { add: yes, verify: yes, chooseServices: yes, setDefault: yes, remove: yes } },
      '/api/domains/b.test/records': { domain: 'b.test', services: [], records: [], sources: [], ok: 0, missing: 0, mismatch: 0, unknown: 0 },
    });
    show(<Routes><Route path="/setup/domains/:domain" element={<DomainsPage />} /></Routes>, '/setup/domains/b.test');
    fireEvent.click(await screen.findByRole('switch', { name: 'Use for email' }));
    if (on) {
      await question('Turn off email for b.test?');
      expect(writes).toEqual([]);
      await answer('Turn off email for b.test?', 'Turn off email');
    }
    await waitFor(() => expect(writes.map((w) => w.body)).toEqual([{ supportedServices: on ? [] : ['email'] }]));
  }, 30_000);
});

it.each([
  ['/users', () => <UsersPage me={me} />, 'Add a user'],
  ['/groups', () => <GroupsPage me={me} />, 'Add a group'],
])('opens the form of %s?add=1 and leaves the parameter out of the address', async (path, page, title) => {
  serve();
  show(page(), `${path}?add=1&x=1`);
  await question(title);
  await waitFor(() => expect(address).toBe(`${path}?x=1`));
  expect(titled(title)).toBeTruthy();
}, 30_000);
