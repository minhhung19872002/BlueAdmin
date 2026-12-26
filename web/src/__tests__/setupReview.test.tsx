import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App } from 'antd';
import dayjs from 'dayjs';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import { meKey, type Me } from '../api/me';
import { ApiError } from '../api/client';
import { PageBoundary } from '../app/PageBoundary';
import { DescriptorForm } from '../components/DescriptorForm';
import { changedFrom } from '../lib/catalogChange';
import { dnsSummaryType } from '../lib/dnsSummary';
import { isAfterToday, pickedDayEnd, pickedDayStart, pickedMoment, toPicker } from '../lib/pickedDay';
import { BillingNotificationsPage } from '../modules/billing/BillingNotificationsPage';
import { BillsPage } from '../modules/billing/BillsPage';
import { MarketplacePage } from '../modules/billing/MarketplacePage';
import { OperatorOverviewPage, OperatorPostsPage } from '../modules/operator/OperatorPages';
import { MigrationPage } from '../modules/setup/MigrationPage';
import { SetupGuidePage } from '../modules/setup/SetupGuidePage';
import '../i18n';

const me = { locale: 'en', timeZone: 'Asia/Ho_Chi_Minh', permissions: ['BillingManage'], prefs: { favoriteSetupSteps: [], pinnedNav: ['users'] } } as unknown as Me;
type Answer = (url: string, init?: RequestInit) => [number, unknown];
const calls: { url: string; method: string; body: unknown }[] = [];

function serve(answer: Answer) {
  calls.length = 0;
  vi.spyOn(globalThis, 'fetch').mockImplementation((input, init) => {
    const url = String(input);
    calls.push({ url, method: init?.method ?? 'GET', body: init?.body ? JSON.parse(String(init.body)) : undefined });
    const [status, body] = answer(url, init);
    return Promise.resolve(new Response(JSON.stringify(body), { status }));
  });
}

function show(page: ReactNode) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData(meKey, me);
  render(
    <App>
      <QueryClientProvider client={client}>
        <MemoryRouter>{page}</MemoryRouter>
      </QueryClientProvider>
    </App>,
  );
  return client;
}

const ok = <T,>(value: T) => ({ ok: true, state: 'Ok', system: 'MAIL', value });
const connection = { id: 'c1', kind: 'M365', name: 'Old tenant', directoryId: '0'.repeat(36), clientId: '1'.repeat(36), hasSecret: true, secretExpiresAt: '2027-03-01T10:00:00Z', check: null, etag: 'e1' };
const batch = (id: string, status = 'DONE') => ({ id, name: `Wave ${id}`, kind: 'M365', status, workloads: ['MAIL'], counts: { users: 2, done: 2 }, runs: 1, lastRunAt: null });

beforeAll(() => {
  globalThis.ResizeObserver ??= class {
    observe() {}
    unobserve() {}
    disconnect() {}
  };
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
});
afterEach(() => vi.restoreAllMocks());

describe('dates of pickers', () => {
  const zone = 'Asia/Ho_Chi_Minh';
  it("reads a picked day on the admin's clock, whatever time the picker carries", () => {
    const day = dayjs('2026-01-05T15:32');
    expect(pickedDayStart(day, zone)).toBe('2026-01-04T17:00:00.000Z');
    expect(pickedDayEnd(day, zone)).toBe('2026-01-05T16:59:59.999Z');
    expect(pickedMoment(day, zone)).toBe('2026-01-05T08:32:00.000Z');
    expect(pickedDayStart(null, zone)).toBeNull();
  });

  it('shows the same day back and leaves an unchanged value alone', () => {
    const was = '2026-01-05T20:15:42Z';
    expect(toPicker(was, zone)!.format('YYYY-MM-DD HH:mm')).toBe('2026-01-06 03:15');
    expect(pickedDayEnd(toPicker(was, zone), zone, was)).toBe(was);
    expect(pickedMoment(toPicker(was, zone), zone, was)).toBe(was);
    expect(toPicker('2026-01-05', 'America/New_York')!.format('YYYY-MM-DD')).toBe('2026-01-05');
    expect(toPicker(null, zone)).toBeUndefined();
  });

  it("knows today on the admin's clock", () => {
    const now = new Date('2026-01-05T20:00:00Z');
    expect(isAfterToday(dayjs('2026-01-06'), zone, now)).toBe(false);
    expect(isAfterToday(dayjs('2026-01-06'), 'UTC', now)).toBe(true);
  });
});

it('calls DNS right only when something was checked and every product answered', () => {
  const none = { ok: 0, missing: 0, mismatch: 0, unknown: 0, sources: [{ records: { ok: true } }] };
  expect(dnsSummaryType({ ...none, ok: 2 })).toBe('success');
  expect(dnsSummaryType({ ...none, unknown: 3 })).toBe('info');
  expect(dnsSummaryType(none)).toBe('info');
  expect(dnsSummaryType({ ...none, ok: 2, sources: [{ records: { ok: false } }] })).toBe('info');
  expect(dnsSummaryType({ ...none, ok: 2, missing: 1 })).toBe('warning');
});

it('marks a reviewed value that was empty at the last approval', () => {
  expect(changedFrom('text', null, true)).toBeNull();
  expect(changedFrom('text', null)).toBeUndefined();
  expect(changedFrom(['a'], ['a'])).toBeUndefined();
  expect(changedFrom(['a', 'b'], ['a'])).toEqual(['a']);
  expect(changedFrom(null, undefined, true)).toBeUndefined();
});

describe('pages', () => {
  it('keeps the secret expiry when only the name of a connection changes', async () => {
    serve((url) => (url.includes('/connections/') ? [200, connection] : [200, { connections: ok({ items: [connection] }), batches: ok({ items: [] }), nextCursor: null }]));
    show(<MigrationPage />);
    fireEvent.click(await screen.findByText('Connections'));
    fireEvent.click(await screen.findByRole('button', { name: 'Edit' }));
    fireEvent.change(await screen.findByLabelText('Name'), { target: { value: 'New name' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(calls.find((c) => c.method === 'PATCH')?.body).toEqual({ name: 'New name' }));
  }, 30_000);

  it('reaches the batches after the first page', async () => {
    serve((url) => [200, { connections: ok({ items: [connection] }), batches: ok({ items: [batch(url.includes('cursor=p2') ? 'two' : 'one')] }), nextCursor: url.includes('cursor') ? null : 'p2' }]);
    show(<MigrationPage />);
    await screen.findByText('Wave one');
    fireEvent.click(screen.getByRole('button', { name: 'Next' }));
    await screen.findByText('Wave two');
  }, 30_000);

  it('does not say there are no batches or invoices when the answer did not come', async () => {
    serve(() => [500, { code: 'http_500' }]);
    show(
      <>
        <MigrationPage />
        <BillsPage />
      </>,
    );
    await waitFor(() => expect(screen.getAllByText('Something went wrong')).toHaveLength(2));
    expect(screen.queryByText('No batches yet')).toBeNull();
    expect(screen.queryByRole('region', { name: 'Invoices' })).toBeNull();
  }, 30_000);

  it('offers no empty billing notification form that would drop the recipients', async () => {
    serve(() => [500, { code: 'http_500' }]);
    show(<BillingNotificationsPage me={me} />);
    await screen.findByText('Something went wrong');
    expect(screen.queryByRole('button', { name: 'Save' })).toBeNull();
  }, 30_000);

  it('does not call a license "not bought" when its status is unknown', async () => {
    const down = { ok: false, state: 'Unavailable', system: 'ID', value: null };
    serve(() => [200, { products: [{ key: 'MAIL', name: 'BlueMail', adminCenterUrl: null, skus: [{ sku: 'mail.standard', seats: down }] }], subscriptions: down, purchaseRequest: { available: false } }]);
    show(<MarketplacePage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Details of BlueMail' }));
    await screen.findByText('Status not available');
    expect(screen.queryByText('Not bought')).toBeNull();
  }, 30_000);

  it('keeps the operator overview when a later refresh fails', async () => {
    let up = true;
    serve(() => (up ? [200, { services: [], openIncidents: 7, openSupport: 0, overdueSupport: 0, openPurchaseRequests: 0, tenants: ok([]), platformAdminUrl: null }] : [502, {}]));
    const client = show(<OperatorOverviewPage />);
    await screen.findByText('7');
    up = false;
    await client.refetchQueries({ queryKey: ['overview'] });
    await screen.findByText('Something went wrong');
    expect(screen.getByText('7')).toBeTruthy();
  }, 30_000);

  it("shows and sends a post's dates on the admin's clock, unchanged when nobody changed them", async () => {
    const dates = { actBy: '2026-01-05T20:15:42Z', rolloutStartAt: null, rolloutEndAt: null, publishedAt: '2026-01-01T18:30:12Z' };
    serve((_, init) => [200, init?.method === 'PUT' ? {} : [{ id: 'p1', title: { en: 'Old news' }, body: { en: 'Body' }, category: 'StayInformed', services: [], tags: [], audience: null, scheduled: false, helpful: 0, notHelpful: 0, ...dates }]]);
    show(<OperatorPostsPage me={me} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Old news' }));
    expect(((await screen.findByLabelText('Publish at (empty = now)')) as HTMLInputElement).value).toBe('2026-01-02 01:30');
    expect(document.querySelector<HTMLInputElement>('#actBy')!.value).toBe('2026-01-06');
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(calls.find((c) => c.method === 'PUT')?.body).toMatchObject(dates));
  }, 30_000);

  it('keeps both stars clicked one right after the other', async () => {
    const step = (key: string) => ({ key, state: 'Todo', request: null, url: null, detail: null });
    let release: () => void = () => undefined;
    serve(() => [200, { steps: [step('domain'), step('users')], done: 0, total: 2 }]);
    const get = vi.mocked(globalThis.fetch).getMockImplementation()!;
    vi.mocked(globalThis.fetch).mockImplementation(async (input, init) => {
      const answer = await get(input, init);
      if (init?.method !== 'PUT') return answer;
      await new Promise<void>((done) => (release = done));
      return new Response(String(init.body), { status: 200 });
    });
    show(<SetupGuidePage />);
    const stars = await screen.findAllByRole('button', { name: /^Favorite: / });
    fireEvent.click(stars[0]!);
    await waitFor(() => expect(calls.filter((c) => c.method === 'PUT')).toHaveLength(1));
    fireEvent.click(stars[1]!);
    await waitFor(() => expect(calls.filter((c) => c.method === 'PUT')).toHaveLength(2));
    expect(calls.filter((c) => c.method === 'PUT')[1]!.body).toEqual({ favoriteSetupSteps: ['domain', 'users'], pinnedNav: ['users'] });
    release();
  }, 30_000);

  it('points at the field a product refused', async () => {
    const field = (key: string, label: string) => ({ key, label, type: 'string', value: '', editable: true });
    render(
      <App>
        <DescriptorForm doc={{ etag: 'e', fields: [field('a', 'First'), field('b', 'Second')] }} canEdit locale="en" timeZone="UTC" onSave={() => Promise.reject(new ApiError(400, 'field_invalid', 'b'))} />
      </App>,
    );
    fireEvent.change(screen.getByLabelText('Second'), { target: { value: 'x' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    const alert = await screen.findByText("The value doesn't meet the field's rules.", { selector: '.ba-field *' });
    expect(alert.closest('.ba-field')!.textContent).toContain('Second');
    fireEvent.change(screen.getByLabelText('Second'), { target: { value: 'xy' } });
    expect(screen.queryByText("The value doesn't meet the field's rules.", { selector: '.ba-field *' })).toBeNull();
  }, 30_000);

  it('shows an error for a page whose script is gone, and the next page as usual', () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    const Gone = (): ReactNode => {
      throw new TypeError('Failed to fetch dynamically imported module');
    };
    const { rerender } = render(<PageBoundary path="/a"><Gone /></PageBoundary>);
    expect(screen.getByRole('button', { name: 'Try again' })).toBeTruthy();
    rerender(<PageBoundary path="/b">Next page</PageBoundary>);
    expect(screen.getByText('Next page')).toBeTruthy();
  });
});
