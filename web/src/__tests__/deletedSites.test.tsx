import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { App } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { SitesPage } from '../modules/groups/SitesPage';
import i18n from '../i18n';

const row = (id: string, name: string) => ({
  site: { id, name, url: `https://drive.test/sites/${id}`, owners: ['u1'], storageUsedBytes: 5 * 1024 * 1024, storageQuotaBytes: null, externalSharing: null, createdAt: null, lastActivityAt: null, etag: '"1"', deletedAt: '2026-12-20T03:04:00Z' },
  owners: [{ id: 'u1', displayName: 'Ann', userPrincipalName: null }],
});
const list = (over: object = {}) => ({ sites: { ok: true, state: 'Ok', system: 'DRIVE', value: [row('s1', 'Old team')] }, nextCursor: null, canEdit: true, adminCenterUrl: null, ...over });

let deleted: (url: URL) => { status?: number; body: unknown };
let restore: { status?: number; body: unknown };
const calls: string[] = [];

const show = () =>
  render(
    <App>
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter initialEntries={['/groups/sites?tab=deleted']}>
          <SitesPage />
        </MemoryRouter>
      </QueryClientProvider>
    </App>,
  );

beforeAll(async () => {
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  await i18n.changeLanguage('en');
});
beforeEach(() => {
  calls.length = 0;
  deleted = () => ({ body: list() });
  restore = { body: row('s1', 'Old team') };
  vi.spyOn(globalThis, 'fetch').mockImplementation((input, init) => {
    const url = new URL(String(input), 'https://admin.test');
    calls.push(`${init?.method ?? 'GET'} ${url.pathname}${url.search}`);
    const a = url.pathname === '/api/me' ? { body: { locale: 'en', timeZone: 'Asia/Ho_Chi_Minh' } } : url.pathname.endsWith('/restore') ? restore : url.pathname === '/api/sites/deleted' ? deleted(url) : { status: 500, body: { code: 'http_500' } };
    return Promise.resolve(new Response(JSON.stringify(a.body), { status: a.status ?? 200 }));
  });
});
afterEach(() => vi.restoreAllMocks());

describe('deleted sites', () => {
  it('shows name, address, owner and when, and restores only after the confirmation', async () => {
    show();
    expect(await screen.findByText('Old team')).toBeTruthy();
    expect(screen.getByText('https://drive.test/sites/s1').closest('a')).toBeNull();
    expect(screen.getByText('Ann')).toBeTruthy();
    // 03:04 UTC in the admin's own time zone.
    expect(await screen.findByText(/Dec 20, 2026.*10:04/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Restore Old team' }));
    const dialog = await screen.findByRole('dialog', { name: 'Restore site Old team?' });
    expect(calls.some((c) => c.startsWith('POST'))).toBe(false);
    fireEvent.click(within(dialog).getByRole('button', { name: 'Restore' }));
    expect(await screen.findByText('Site Old team restored')).toBeTruthy();
    expect(calls).toContain('POST /api/sites/s1/restore');
  }, 30_000);

  it('says a refused restore and reads the list again', async () => {
    restore = { status: 404, body: { code: 'site_not_found' } };
    show();
    fireEvent.click(await screen.findByRole('button', { name: 'Restore Old team' }));
    const reads = () => calls.filter((c) => c.startsWith('GET /api/sites/deleted')).length;
    const before = reads();
    fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Restore' }));
    expect(await screen.findByText('The site no longer exists')).toBeTruthy();
    await waitFor(() => expect(reads()).toBe(before + 1));
  }, 30_000);

  it('says not supported instead of an empty list', async () => {
    deleted = () => ({ body: list({ sites: { ok: false, state: 'Unsupported', system: 'DRIVE', value: null } }) });
    show();
    expect(await screen.findByText('Not supported yet by BlueDrive')).toBeTruthy();
    expect(screen.queryByText('No deleted sites')).toBeNull();
    expect(screen.queryByRole('table')).toBeNull();
  }, 30_000);

  it('tells no deleted sites from none that match, and searches from the first page', async () => {
    deleted = (url) => ({ body: list({ sites: { ok: true, state: 'Ok', system: 'DRIVE', value: url.searchParams.has('search') ? [] : [row(url.searchParams.get('cursor') ?? 's1', 'Old team')] }, nextCursor: '2' }) });
    show();
    await screen.findByText('Old team');
    fireEvent.click(screen.getByRole('button', { name: 'Next' }));
    await waitFor(() => expect(calls).toContain('GET /api/sites/deleted?top=50&cursor=2'));
    fireEvent.change(screen.getByRole('searchbox', { name: 'Search deleted sites' }), { target: { value: ' sales ' } });
    fireEvent.keyDown(screen.getByRole('searchbox', { name: 'Search deleted sites' }), { key: 'Enter', code: 'Enter', keyCode: 13 });
    expect(await screen.findByText('No deleted sites match your search')).toBeTruthy();
    expect(calls).toContain('GET /api/sites/deleted?top=50&search=sales');
  }, 30_000);

  it('offers no restore without the right, and an error with a retry when the list fails', async () => {
    deleted = () => ({ body: list({ canEdit: false }) });
    const first = show();
    await screen.findByText('Old team');
    expect(screen.queryByRole('button', { name: /Restore/ })).toBeNull();
    first.unmount();
    deleted = () => ({ status: 500, body: { code: 'http_500' } });
    show();
    expect(await screen.findByRole('button', { name: 'Try again' })).toBeTruthy();
    expect(screen.queryByText('No deleted sites')).toBeNull();
  }, 30_000);
});
