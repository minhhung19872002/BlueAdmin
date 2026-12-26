import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import { App } from 'antd';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import type { Me } from '../api/me';
import { ReportedIssues } from '../modules/health/ReportIssue';
import { OperatorPostsPage, OperatorSupportPage } from '../modules/operator/OperatorPages';
import { SupportPage } from '../modules/support/SupportPage';
import { UsersPage } from '../modules/users/UsersPage';

const me = { locale: 'en', timeZone: 'UTC', email: 'a@b.test', navigation: [], units: [], permissions: ['UsersRead', 'SupportRead'], prefs: { homeLayout: [], dismissedActions: [] } } as unknown as Me;

const request = { id: 'r1', number: 'S-1', title: 'Slow mail', service: 'MAIL', severity: 'B', status: 'New', createdAt: '2026-12-26T00:00:00Z' };
const post = { id: 'p1', title: { en: 'Hello' }, body: { en: 'B' }, category: 'StayInformed', services: [], tags: [], audience: null, publishedAt: '2026-12-26T00:00:00Z', helpful: 0, notHelpful: 0 };
const person = { id: 'u1', displayName: 'Lan', userPrincipalName: 'lan@acme.test', licenses: [], accountEnabled: true };

function serve(more: boolean) {
  const headers: HeadersInit = more ? { 'X-BA-More': 'true' } : {};
  vi.spyOn(globalThis, 'fetch').mockImplementation((url) => {
    const u = String(url);
    const body = u.startsWith('/api/operator/posts') ? [post] : u.startsWith('/api/users?') ? { users: { ok: true, state: 'Ok', system: 'ID', value: [person] }, nextCursor: null, count: null, more } : /support/.test(u) ? [request] : undefined;
    return Promise.resolve(body ? new Response(JSON.stringify(body), { headers }) : new Response(JSON.stringify({ code: 'internal_error' }), { status: 500 }));
  });
}

const show = (page: ReactNode) =>
  render(
    <App>
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter>{page}</MemoryRouter>
      </QueryClientProvider>
    </App>,
  );

beforeAll(() => {
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  globalThis.ResizeObserver ??= class { observe() {} unobserve() {} disconnect() {} } as unknown as typeof ResizeObserver;
});
afterEach(() => vi.restoreAllMocks());

describe('a list with only its first entries', () => {
  const pages: [string, () => ReactNode, string, RegExp][] = [
    ['support requests', () => <SupportPage me={me} />, 'Slow mail', /^Only the newest 1 requests/],
    ['reported issues', () => <ReportedIssues me={me} />, 'Slow mail', /^Only the newest 1 reported/],
    ['support desk', () => <OperatorSupportPage me={me} />, 'Slow mail', /^Only the 1 requests due first/],
    ['operator posts', () => <OperatorPostsPage me={me} />, 'Hello', /^Only the newest 1 posts/],
    ['users', () => <UsersPage me={me} />, 'Lan', /^Only the first 1 people/],
  ];

  it.each(pages)('says there are more, and only then: %s', async (_, page, row, notice) => {
    serve(true);
    const first = show(page());
    expect(await screen.findByText(row)).toBeTruthy();
    expect(screen.getByText(notice)).toBeTruthy();
    first.unmount();
    serve(false);
    show(page());
    expect(await screen.findByText(row)).toBeTruthy();
    expect(screen.queryByText(notice)).toBeNull();
  }, 30_000);
});
