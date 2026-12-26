import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { App } from 'antd';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import type { Me } from '../api/me';
import { recText, type Recommendation } from '../api/insights';
import { AppShell } from '../components/AppShell';
import { HelpPanel } from '../components/HelpPanel';
import { LineChart } from '../components/LineChart';
import { NotificationBell } from '../components/NotificationBell';
import i18n from '../i18n';
import { NetworkPage } from '../modules/health/NetworkPage';
import { ProductFeedbackPage } from '../modules/health/ProductFeedbackPage';
import { CardBody } from '../modules/home/HomeCards';
import { RecommendationsPage } from '../modules/home/RecommendationsPage';
import { CatalogReviewsPage } from '../modules/operator/CatalogReviewsPage';
import { AdoptionPage } from '../modules/reports/AdoptionPage';
import { ReportsPage } from '../modules/reports/ReportsPage';
import { SupportThread } from '../modules/support/SupportThread';

const me = {
  locale: 'en', timeZone: 'Asia/Ho_Chi_Minh', email: 'a@b.test', displayName: 'An', navigation: [], units: [], roles: [],
  permissions: ['UsersRead', 'SupportRead', 'SupportWrite', 'FeedbackRead', 'HealthRead'], prefs: { homeLayout: [], dismissedActions: [], pinnedNav: [] },
} as unknown as Me;

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status });
/** Answers by the start of the path; anything else fails. */
const serve = (answers: Record<string, () => Response>) =>
  vi.spyOn(globalThis, 'fetch').mockImplementation((url) => {
    const key = Object.keys(answers).filter((k) => String(url).startsWith(k)).sort((a, b) => b.length - a.length)[0];
    return Promise.resolve(key ? answers[key]() : json({ code: 'internal_error' }, 500));
  });
const show = (page: ReactNode, path = '/') =>
  render(
    <App>
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter initialEntries={[path]}>{page}</MemoryRouter>
      </QueryClientProvider>
    </App>,
  );
const asked = () => screen.findAllByText(i18n.t('common.discardTitle'));

beforeAll(() => {
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  globalThis.ResizeObserver ??= class { observe() {} unobserve() {} disconnect() {} } as unknown as typeof ResizeObserver;
});
afterEach(async () => {
  vi.restoreAllMocks();
  localStorage.clear();
  await act(() => i18n.changeLanguage('en'));
});

describe('closing asks before what was typed is lost', () => {
  const request = (status: string) => ({ id: 'r1', number: 'SR-1', title: 'Mail', description: 'x', service: 'MAIL', kind: 'Question', severity: 'C', status, contact: { name: 'A', email: 'a@b.test' }, createdAt: '2026-12-26T00:00:00Z', attachments: [], messages: [], nudge: null });
  const open = async (status: string) => {
    const onClose = vi.fn();
    serve({
      '/api/operator/support/r1': () => json(request(status)),
      '/api/operator/support/r1/session': () => json({ url: 'https://id.test/once', endsAt: null, request: null }),
      '/api/operator/support/r1/session-requests': () => json({ ok: true, value: [] }),
    });
    show(<SupportThread me={me} id="r1" operator onClose={onClose} />);
    const user = await screen.findByRole('textbox', { name: 'User ID' });
    return { onClose, user, reason: screen.getByRole('textbox', { name: 'Reason' }) };
  };
  const close = () => fireEvent.click(document.querySelector('.ant-drawer-close')!);

  // An operator can open a support session from a closed request too.
  it.each(['New', 'Closed'])('the support session fields of a request that is %s', async (status) => {
    const { onClose, user, reason } = await open(status);
    fireEvent.change(user, { target: { value: 'u-1' } });
    fireEvent.change(reason, { target: { value: 'Looks at the rule' } });
    close();
    await asked();
    expect(onClose).not.toHaveBeenCalled();
  }, 30_000);

  it('but not once the session is there, nor when the fields are empty again', async () => {
    const { onClose, user, reason } = await open('New');
    fireEvent.change(user, { target: { value: 'u-1' } });
    fireEvent.change(user, { target: { value: '' } });
    close();
    expect(onClose).toHaveBeenCalledTimes(1);
    fireEvent.change(user, { target: { value: 'u-1' } });
    fireEvent.change(reason, { target: { value: 'Looks at the rule' } });
    fireEvent.click(screen.getByRole('button', { name: 'Open support session' }));
    await waitFor(() => expect((reason as HTMLInputElement).value).toBe(''));
    close();
    expect(onClose).toHaveBeenCalledTimes(2);
  }, 30_000);

  it('a reply stays guarded when a session was opened next to it', async () => {
    const { onClose, user, reason } = await open('New');
    fireEvent.change(screen.getByRole('textbox', { name: i18n.t('support.reply') }), { target: { value: 'Hello' } });
    fireEvent.change(user, { target: { value: 'u-1' } });
    fireEvent.change(reason, { target: { value: 'x' } });
    fireEvent.change(user, { target: { value: '' } });
    fireEvent.change(reason, { target: { value: '' } });
    close();
    await asked();
    expect(onClose).not.toHaveBeenCalled();
  }, 30_000);

  it('a new office', async () => {
    serve({ '/api/health/network/locations': () => json({ locations: [], canEdit: true }) });
    show(<NetworkPage me={me} />, '/health/network?tab=locations');
    fireEvent.click(await screen.findByRole('button', { name: /Add location/ }));
    fireEvent.change(await screen.findByRole('textbox', { name: 'Name' }), { target: { value: 'Head office' } });
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    await asked();
    expect(screen.getByRole('textbox', { name: 'Name' })).toBeTruthy();
  }, 30_000);

  it('the reason for rejecting an app', async () => {
    const review = { applicationId: 'a1', application: 'Notes', publisher: 'P', publisherDomain: null, verifiedPublisher: false, description: null, category: 'OTHER', scopes: [], redirectUris: [], homepageUrl: null, privacyUrl: null, termsUrl: null, submittedAt: '2026-12-26T00:00:00Z', status: 'PENDING_REVIEW', reviewReason: null, previous: null };
    serve({ '/api/me': () => json(me), '/api/operator/': () => json({ ok: true, value: [review] }) });
    show(<CatalogReviewsPage />);
    fireEvent.click(await screen.findByRole('button', { name: i18n.t('catalogReview.rejectOf', { name: 'Notes' }) }));
    const box = await screen.findByRole('textbox');
    fireEvent.change(box, { target: { value: 'The name copies another app' } });
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }));
    await asked();
    expect(box.isConnected).toBe(true);
  }, 30_000);
});

describe('recommended actions', () => {
  const rec = (r: Partial<Recommendation>): Recommendation => ({ id: 'x', product: 'ID', productName: 'BlueID', code: 'c', severity: 'INFO', title: null, description: null, count: null, path: '/x', url: null, dismissed: false, ...r });
  const home = (recommendations: Recommendation[]) => serve({ '/api/home': () => json({ products: [], recommendations, blueIdRecommendations: { ok: true, value: true } }) });

  it('does not call a percentage a number of items', async () => {
    home([
      rec({ id: '1', code: 'mfaCoverage', titleKey: 'home.id.action.mfaCoverage.title', descriptionKey: 'home.id.action.mfaCoverage.description', count: 17 }),
      rec({ id: '2', product: 'MAIL', productName: 'BlueMail', title: 'Mailboxes are nearly full', count: 4 }),
    ]);
    show(<RecommendationsPage me={me} />);
    expect(await screen.findByText(/About 17% of members/)).toBeTruthy();
    expect(screen.queryByText('17 items')).toBeNull();
    expect(screen.getByText('4 items')).toBeTruthy();
  });

  it('names the license whose seats are used up', async () => {
    const r = rec({ code: 'seatsFull:mail.standard', titleKey: 'home.id.action.seatsFull.title', count: 10 });
    expect(recText(i18n.t, r).title).toBe('All mail.standard seats are used');
    await act(() => i18n.changeLanguage('vi'));
    expect(recText(i18n.t, r).title).toContain('mail.standard');
  });

  it('says on the home page which service each one is about', async () => {
    home([rec({ id: '1', product: 'MAIL', productName: 'BlueMail', title: 'A record is missing' }), rec({ id: '2', product: 'CHAT', productName: 'BlueChat', title: 'A record is missing' })]);
    show(<CardBody cardKey="recommended" me={me} />);
    const rows = await screen.findAllByRole('listitem').catch(() => [...document.querySelectorAll<HTMLElement>('.ant-list-item')]);
    expect(rows.map((x) => x.textContent)).toEqual(['InfoA record is missingBlueMail', 'InfoA record is missingBlueChat']);
  });
});

it('home cards count one thing as one', async () => {
  serve({ '/api/domains': () => json({ domains: { ok: true, value: [{ name: 'a.test', verified: true }] } }) });
  const { container } = show(<CardBody cardKey="domains" me={me} />);
  await screen.findByText('All verified');
  expect(container.textContent).toContain('1 domain');
  expect(container.textContent).not.toContain('1 domains');
});

describe('charts', () => {
  const draw = (values: (number | null)[], unit?: 'bytes' | 'percent', x = values.map((_, i) => `d${i}`)) => (
    <LineChart title="Use" x={x} series={[{ key: 's', label: 'Series', values }]} locale="en" formatX={(v) => v} unit={unit} />
  );
  const axis = (c: HTMLElement) => [...c.querySelectorAll('.ba-chart-axis[dominant-baseline]')].map((n) => n.textContent);

  it('count people in whole numbers', () => {
    const { container, rerender } = render(draw([0, 1]));
    expect(axis(container)).toEqual(['0', '1', '2']);
    rerender(draw([2, 5]));
    expect(axis(container)).toEqual(['0', '3', '6']);
    rerender(draw([12, 14]));
    expect(axis(container)).toEqual(['0', '10', '20']);
  });

  it('show bytes and percentages with their unit', () => {
    const { container, rerender } = render(draw([1024 ** 3, 3 * 1024 ** 3], 'bytes'));
    expect(axis(container)).toEqual(['0 B', '1.5 GB', '3 GB']);
    rerender(draw([40, 100], 'percent'));
    expect(axis(container)).toEqual(['0%', '50%', '100%']);
  });

  it('leave room for long numbers beside the lines', () => {
    const { container } = render(draw([12_345_678, 1]));
    const label = container.querySelector('.ba-chart-axis[dominant-baseline]:last-of-type')!;
    expect(Number(label.getAttribute('x'))).toBeGreaterThan('20,000,000'.length * 6);
  });

  it('keep the hint inside the chart, and drop it when its day is gone', () => {
    const { container, rerender } = render(draw([1, 2, 3, 4]));
    const area = container.querySelector('rect')!;
    area.getBoundingClientRect = () => ({ left: 0, width: 100 }) as DOMRect;
    fireEvent.mouseMove(area, { clientX: 100 });
    const tip = screen.getByRole('status');
    // At the right edge the hint ends at the line instead of being centred on it.
    expect(tip.style.transform).toBe(`translateX(-${tip.style.insetInlineStart})`);
    rerender(draw([1, 2]));
    expect(screen.queryByRole('status')).toBeNull();
    expect(container.innerHTML).not.toContain('NaN');
  });

  it('of one report never put bytes and people on one scale', async () => {
    const columns = [
      { key: 'date', type: 'date', label: 'Date' }, { key: 'users', type: 'number', label: 'People', chart: true },
      { key: 'size', type: 'bytes', label: 'Storage', chart: true },
    ].map((c) => ({ labelKey: null, chart: null, ...c }));
    serve({
      '/api/reports/active-users': () => json({ period: 'D30', dates: [], series: [] }),
      '/api/reports': () => json({ concealNames: false, products: [{ product: 'DRIVE', name: 'BlueDrive', reports: { ok: true, value: [{ name: 'storage', title: 'Storage used', kind: 'DAILY', periods: ['D30'], columns, description: null }] } }] }),
      '/api/reports/DRIVE/storage': () => json({ product: 'DRIVE', concealed: false, data: { columns, rows: [{ date: '2026-12-02', users: 4, size: 2 * 1024 ** 3 }, { date: '2026-12-01', users: 3, size: 1024 ** 3 }], nextCursor: null } }),
    });
    show(<ReportsPage me={me} />, '/reports?report=DRIVE/storage');
    const people = await screen.findByRole('figure', { name: 'Storage used: People' });
    expect(axis(people)).toEqual(['0', '2', '4']);
    expect(axis(screen.getByRole('figure', { name: 'Storage used: Storage' }))).toEqual(['0 B', '1 GB', '2 GB']);
  }, 30_000);
});

it('the adoption score writes percentages the Vietnamese way', async () => {
  await act(() => i18n.changeLanguage('vi'));
  serve({
    '/api/reports/adoption': () => json({ period: 'D30', people: { ok: true, value: 6 }, score: 67, sources: [], categories: [{ key: 'communication', measured: true, activeUsers: 4, percent: 66.7, products: ['BlueChat'] }], experience: { sessions: 153, poorSessions: 18, goodPercent: 88.2, products: ['BlueChat'], sources: [] } }),
    '/api/reports/adoption/history': () => json([]),
  });
  show(<AdoptionPage />);
  expect(await screen.findByText('66,7%')).toBeTruthy();
  expect(screen.getByText('88,2%')).toBeTruthy();
});

it('feedback and where it came from are on separate lines', async () => {
  const item = { id: 'f1', submittedAt: '2026-12-25T00:00:00Z', kind: 'PROBLEM', rating: 2, text: 'Attachments do not open', area: 'general', areaLabel: 'General', platform: 'web', appVersion: '1.0', user: null };
  serve({ '/api/health/feedback': () => json({ items: [{ service: 'MAIL', serviceName: 'BlueMail', item }], sources: [], cursors: {}, from: '', to: '' }) });
  show(<ProductFeedbackPage />);
  const cell = (await screen.findByRole('button', { name: 'Attachments do not open' })).closest('td')!;
  expect(cell.querySelector('br')).not.toBeNull();
});

describe('the top bar', () => {
  it('help starts again after it was closed', async () => {
    serve({ '/api/support/suggestions': () => json([{ id: 'p1', title: 'Retirement of legacy sign-in' }]) });
    show(<HelpPanel me={me} />);
    fireEvent.click(screen.getByRole('button', { name: 'Help & support' }));
    fireEvent.change(await screen.findByRole('searchbox'), { target: { value: 'legacy' } });
    expect(await screen.findByText('Retirement of legacy sign-in')).toBeTruthy();
    fireEvent.click(document.querySelector('.ant-drawer-close')!);
    await waitFor(() => expect(screen.queryByRole('searchbox')).toBeNull());
    fireEvent.click(screen.getByRole('button', { name: 'Help & support' }));
    expect(((await screen.findByRole('searchbox')) as HTMLInputElement).value).toBe('');
    expect(screen.queryByText('Retirement of legacy sign-in')).toBeNull();
  }, 30_000);

  it('notifications that cannot be read say so', async () => {
    serve({ '/api/me': () => json(me) });
    show(<NotificationBell />);
    fireEvent.click(screen.getByRole('button', { name: /notifications/i }));
    const panel = await screen.findByRole('dialog');
    expect(await within(panel).findByRole('button', { name: i18n.t('app.retry') })).toBeTruthy();
  });

  it('the menu marks the page also when it only has pinned entries', async () => {
    const navigation = [{ key: 'home', path: '/', children: [] }, { key: 'recommendations', path: '/recommendations', children: [] }];
    const pinned = { ...me, navigation, prefs: { ...me.prefs, pinnedNav: ['recommendations'], navPinnedOnly: true, theme: 'light' } } as unknown as Me;
    serve({ '/api/me': () => json(pinned) });
    // A desktop: the menu stands beside the page.
    vi.spyOn(window, 'matchMedia').mockImplementation((media) => ({ media, matches: media.includes('min-width'), addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} }) as unknown as MediaQueryList);
    show(<AppShell me={pinned}>x</AppShell>, '/recommendations');
    const entry = (await screen.findAllByRole('menuitem')).find((x) => x.textContent?.includes('Recommended actions'))!;
    expect(entry.className).toContain('ant-menu-item-selected');
  }, 30_000);
});
