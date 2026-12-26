import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen } from '@testing-library/react';
import { App } from 'antd';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import type { Me } from '../api/me';
import i18n from '../i18n';
import { RolesPage } from '../modules/roles/RolesPage';
import { UsersPage } from '../modules/users/UsersPage';

const me = { sub: 'me', locale: 'en', timeZone: 'UTC', permissions: ['UsersRead', 'ReportsRead', 'Operator'] } as unknown as Me;

/** Answers by path (the longest that fits); anything else fails with 500. */
function serve(routes: Record<string, unknown>) {
  vi.spyOn(globalThis, 'fetch').mockImplementation((input) => {
    const url = String(input);
    const hit = Object.keys(routes).filter((k) => url.startsWith(k)).sort((a, b) => b.length - a.length)[0];
    return Promise.resolve(hit ? new Response(JSON.stringify(routes[hit]), { status: 200 }) : new Response('{"code":"http_500"}', { status: 500 }));
  });
}

const show = (ui: ReactNode, path = '/') =>
  render(
    <App>
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter initialEntries={[path]}>{ui}</MemoryRouter>
      </QueryClientProvider>
    </App>,
  );

const ok = (value: unknown) => ({ state: 'Ok', ok: true, system: 'ID', value });

beforeAll(async () => {
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  globalThis.ResizeObserver ??= class {
    observe() {}
    unobserve() {}
    disconnect() {}
  };
  await i18n.changeLanguage('en');
});
afterEach(() => vi.restoreAllMocks());

const person = (i: number) => ({ id: `u${i}`, displayName: `Person ${i}`, userPrincipalName: `p${i}@acme.test`, licenses: [], accountEnabled: true });

it('shows a view that comes whole a page at a time, and leaves BlueID’s pages alone', async () => {
  const list = { users: ok(Array.from({ length: 300 }, (_, i) => person(i))), nextCursor: null as string | null, count: null, more: false };
  serve({ '/api/users?': list, '/api/users/capabilities': {}, '/api/users/priority': { userIds: ok([]), max: 100, canEdit: false } });
  const first = show(<UsersPage me={me} />);
  await screen.findByText('Person 0');
  expect(document.querySelectorAll('tbody tr.ant-table-row')).toHaveLength(50);
  expect(screen.getByTitle('6')).toBeTruthy();
  first.unmount();

  list.users = ok(Array.from({ length: 60 }, (_, i) => person(i)));
  list.nextCursor = 'more';
  show(<UsersPage me={me} />);
  await screen.findByText('Person 59');
  expect(document.querySelectorAll('.ant-pagination')).toHaveLength(0);
}, 30_000);

it('shows the first holders of a role that thousands hold, more on request, and whoever is searched for', async () => {
  const holders = ok(Array.from({ length: 1000 }, (_, i) => ({ assignmentId: `a${i}`, type: 'user', id: `u${i}`, name: `p${i}@acme.test`, scope: 'TENANT' })));
  const role = { code: 'GLOBAL_ADMIN', displayName: 'Global administrator', description: '', privileged: true, permissions: [], holders };
  serve({ '/api/roles': { roles: [role], myRoles: [], assign: { available: true }, scoped: { available: false }, productRoles: ok([]), globalAdmins: ok([]) } });
  show(<RolesPage />);
  await screen.findByText('p0@acme.test');
  const tags = () => document.querySelectorAll('td .ant-tag-close-icon').length;
  expect(tags()).toBe(50);
  fireEvent.click(screen.getByRole('button', { name: 'Show 950 more' }));
  expect(tags()).toBe(250);
  expect(screen.queryByText('p999@acme.test')).toBeNull();
  fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'p999@' } });
  expect(await screen.findByText('p999@acme.test')).toBeTruthy();
}, 30_000);
