import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App } from 'antd';
import dayjs from 'dayjs';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import type { Me } from '../api/me';
import { AdminSearch } from '../components/AdminSearch';
import { LineChart } from '../components/LineChart';
import i18n from '../i18n';
import { readHidden, readHiddenByReport } from '../lib/hiddenColumns';
import { fromWall, toWall, wallRange } from '../lib/zonedPicker';
import { HealthPage } from '../modules/health/HealthPage';
import { NetworkPage } from '../modules/health/NetworkPage';
import { SimplifiedHome } from '../modules/home/SimplifiedHome';
import { AuditPage } from '../modules/reports/AuditPage';
import { ExperiencePage } from '../modules/reports/ExperiencePage';
import { OrgMessageEditor } from '../modules/reports/OrgMessageEditor';
import { OrgMessagesPage } from '../modules/reports/OrgMessagesPage';
import { ReportsPage } from '../modules/reports/ReportsPage';
import { SupportThread } from '../modules/support/SupportThread';

const me = {
  locale: 'en', timeZone: 'Asia/Ho_Chi_Minh', email: 'a@b.test', navigation: [], units: [],
  permissions: ['UsersRead', 'SupportRead', 'FeedbackRead', 'HealthRead'], prefs: { homeLayout: [], dismissedActions: [] },
} as unknown as Me;

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status });
/** Answers by the start of the path; anything else fails. */
const serve = (answers: Record<string, (init?: RequestInit) => Response>) =>
  vi.spyOn(globalThis, 'fetch').mockImplementation((url, init) => {
    const key = Object.keys(answers).filter((k) => String(url).startsWith(k)).sort((a, b) => b.length - a.length)[0];
    return Promise.resolve(key ? answers[key](init) : json({ code: 'internal_error' }, 500));
  });
const show = (page: ReactNode, path = '/', client = new QueryClient({ defaultOptions: { queries: { retry: false } } })) =>
  render(
    <App>
      <QueryClientProvider client={client}>
        <MemoryRouter initialEntries={[path]}>{page}</MemoryRouter>
      </QueryClientProvider>
    </App>,
  );

beforeAll(() => {
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  globalThis.ResizeObserver ??= class { observe() {} unobserve() {} disconnect() {} } as unknown as typeof ResizeObserver;
});
afterEach(async () => {
  vi.restoreAllMocks();
  localStorage.clear();
  await act(() => i18n.changeLanguage('en'));
});

describe('dates picked on the clock of the admin', () => {
  it('shows and sends the time of the zone, whatever the browser is set to', () => {
    const wall = toWall('2026-12-26T18:30:00Z', 'Asia/Ho_Chi_Minh');
    expect(wall.format('YYYY-MM-DD HH:mm')).toBe('2026-12-27 01:30');
    expect(fromWall(wall, 'Asia/Ho_Chi_Minh')).toBe('2026-12-26T18:30:00.000Z');
  });

  it('covers the last minute, but never more than the server takes', () => {
    const from = dayjs('2026-01-01T10:00');
    expect(wallRange(from, from, 'UTC', 90)).toEqual({ from: '2026-01-01T10:00:00.000Z', to: '2026-01-01T10:00:59.999Z' });
    expect(wallRange(from, from.add(90, 'day'), 'UTC', 90).to).toBe('2026-04-01T10:00:00.000Z');
    expect(wallRange(from, from.add(91, 'day'), 'UTC', 90).to).toBe('2026-04-02T10:00:00.000Z');
  });

  it('the audit search fills and sends its range that way', async () => {
    const fetchMock = serve({ '/api/audit/search': () => json({ items: [], sources: [], nextCursor: null }) });
    show(<AuditPage me={me} />);
    const input = document.querySelector<HTMLInputElement>('.ant-picker-range input')!;
    const from = new URL(String(fetchMock.mock.calls[0]![0]), 'https://localhost').searchParams.get('from')!;
    expect(input.value).toBe(toWall(from, 'Asia/Ho_Chi_Minh').format('YYYY-MM-DD HH:mm'));
    fireEvent.click(screen.getByRole('button', { name: 'Search' }));
    await waitFor(() => expect(fetchMock.mock.calls.length).toBeGreaterThan(1));
    const again = new URL(String(fetchMock.mock.calls.at(-1)![0]), 'https://localhost').searchParams.get('from')!;
    expect(again.slice(0, 16)).toBe(from.slice(0, 16));
  }, 30_000);

  it('an organizational message keeps its dates through the editor', async () => {
    serve({ '/api/groups': () => json({ groups: { ok: true, value: [] } }) });
    const save = vi.fn();
    const value = { title: { en: 'Hello' }, body: {}, buttonText: {}, buttonUrl: null, products: [], groups: [], urgent: false, objective: 'OTHER', repeatDays: 0, startAt: '2099-01-01T18:30:00.000Z', endAt: '2099-02-01T18:30:00.000Z' };
    show(<OrgMessageEditor timeZone="Asia/Ho_Chi_Minh" value={value} products={[]} canApprove busy={false} onClose={() => undefined} onSave={save} />);
    expect((await screen.findByLabelText<HTMLInputElement>('Starts')).value).toBe('2099-01-02 01:30');
    fireEvent.click(screen.getByRole('button', { name: 'Save as draft' }));
    await waitFor(() => expect(save).toHaveBeenCalled());
    expect(save.mock.calls[0]![0]).toMatchObject({ startAt: value.startAt, endAt: value.endAt });
  }, 30_000);
});

describe('columns hidden in this browser', () => {
  it('reads a damaged entry as nothing hidden', () => {
    for (const bad of ['null', '[1,2]', '"x"', '{', '7']) {
      localStorage.setItem('k', bad);
      expect(readHidden('k')).toEqual([]);
      expect(readHiddenByReport('k')).toEqual({});
    }
    localStorage.setItem('k', '{"a":["x",1],"b":null}');
    expect(readHiddenByReport('k')).toEqual({ a: ['x'], b: [] });
  });

  it('opens a report over a damaged entry, says when rows are missing and names reports in the new language', async () => {
    localStorage.setItem('ba-report-hidden-columns', 'null');
    const columns = [{ key: 'ip', type: 'string', labelKey: null, label: 'IP', chart: null }];
    serve({
      '/api/reports/active-users': () => json({ period: 'D30', dates: [], series: [] }),
      '/api/reports': () => json({ concealNames: false, products: [{ product: 'ID', name: 'BlueID', reports: { ok: true, value: [{ name: 'signIns', title: 'S', kind: 'LIST', periods: ['D30'], columns, description: null }] } }] }),
      '/api/reports/ID/signIns': () => json({ product: 'ID', concealed: false, data: { columns, rows: [{ ip: '192.0.2.1' }], nextCursor: '5' } }),
    });
    show(<ReportsPage me={me} />, '/reports?report=ID/signIns');
    expect(await screen.findByText('192.0.2.1')).toBeTruthy();
    expect(screen.getByText(i18n.t('reports.firstRows', { count: 1 }))).toBeTruthy();
    fireEvent.click(screen.getByRole('link', { name: 'All reports' }));
    expect(await screen.findByRole('link', { name: 'Active users by person' })).toBeTruthy();
    await act(() => i18n.changeLanguage('vi'));
    expect(screen.getByRole('link', { name: i18n.t('reports.details.title') })).toBeTruthy();
    expect(screen.queryByRole('link', { name: 'Active users by person' })).toBeNull();
  }, 30_000);
});

describe('a source that does not answer', () => {
  it('is an error in the search, not "No results"', async () => {
    serve({});
    show(<AdminSearch me={me} />);
    fireEvent.change(screen.getByRole('combobox'), { target: { value: 'lan' } });
    expect(await screen.findByText(i18n.t('error.internal_error'))).toBeTruthy();
    expect(screen.queryByText('No results')).toBeNull();
  });

  it('does not make the simplified home claim there is nobody', async () => {
    serve({});
    show(<SimplifiedHome me={me} />);
    expect(await screen.findByRole('alert')).toBeTruthy();
    expect(screen.queryByText('All users (0)')).toBeNull();
    expect(screen.queryByRole('table')).toBeNull();
  });

  it('does not leave the network overview loading forever', async () => {
    serve({});
    show(<NetworkPage me={me} />);
    expect(await screen.findByRole('alert')).toBeTruthy();
    expect(document.querySelector('.ant-card-loading')).toBeNull();
  });

  it('does not count as "no feedback"', async () => {
    serve({ '/api/reports/active-users': () => json({ period: 'D30', dates: ['2026-12-01'], series: [{ product: 'MAIL', name: 'BlueMail', values: { ok: true, value: [4] } }] }) });
    show(<ExperiencePage me={me} />);
    const row = (await screen.findByText('BlueMail')).closest('tr')!;
    await screen.findByRole('alert');
    expect([...row.querySelectorAll('td')].map((c) => c.textContent)).toEqual(['BlueMail', '4', '—', '—', '—', '—']);
  });

  it('keeps Service health and its open tab when the next check fails', async () => {
    let up = true;
    serve({ '/api/health': () => (up ? json({ services: [], open: [], history: [], generatedAt: '2026-12-26T00:00:00Z' }) : json({ code: 'internal_error' }, 500)) });
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    show(<HealthPage me={me} />, '/health', client);
    fireEvent.click(await screen.findByText('Issue history'));
    up = false;
    await act(() => client.refetchQueries({ queryKey: ['health'] }));
    expect(await screen.findByRole('alert')).toBeTruthy();
    expect(screen.getByRole('region', { name: 'Issue history' })).toBeTruthy();
  });
});

describe('decisions', () => {
  it('keeps the note when sending a message back did not work', async () => {
    const m = { id: 'm1', status: 'PENDING', title: { en: 'Hello' }, body: {}, buttonText: {}, buttonUrl: null, products: [], groups: [], startAt: '2099-01-01T00:00:00Z', endAt: '2099-02-01T00:00:00Z', urgent: false, objective: 'OTHER', repeatDays: 0, shown: 0, clicked: 0, dismissed: 0 };
    serve({
      '/api/reports/messages': () => json({ messages: [m], products: [], canWrite: true, canApprove: true }),
      '/api/reports/messages/m1/activity': () => json([]),
      '/api/reports/messages/m1/reject': () => json({ code: 'org_message_state' }, 409),
    });
    show(<OrgMessagesPage me={me} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Hello' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Send back' }));
    const note = await screen.findByRole('textbox', { name: i18n.t('orgMessages.noteOptional') });
    fireEvent.change(note, { target: { value: 'Shorter, please' } });
    fireEvent.click(screen.getAllByRole('button', { name: 'Send back' }).at(-1)!);
    expect(await screen.findByText('The message has moved on. Reload the page.')).toBeTruthy();
    expect((note as HTMLTextAreaElement).value).toBe('Shorter, please');
    expect(note.isConnected).toBe(true);
  }, 30_000);

  it('offers no reply, file or closing to someone who may only read requests', async () => {
    const request = { id: 'r1', number: 'SR-1', title: 'Mail', description: 'x', service: 'MAIL', kind: 'Question', severity: 'C', status: 'New', contact: { name: 'A', email: 'a@b.test' }, createdAt: '2026-12-26T00:00:00Z', attachments: [], messages: [], nudge: null };
    serve({ '/api/support/requests/r1': () => json(request) });
    const { unmount } = show(<SupportThread me={me} id="r1" operator={false} onClose={() => undefined} />);
    await screen.findByText('SR-1 · Mail');
    expect(screen.queryByRole('textbox')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Close request' })).toBeNull();
    unmount();
    const fetchMock = serve({ '/api/support/requests/r1': () => json(request) });
    show(<SupportThread me={{ ...me, permissions: ['SupportRead', 'SupportWrite'] }} id="r1" operator={false} onClose={() => undefined} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Close request' }));
    expect(await screen.findByText(i18n.t('support.closeBody'))).toBeTruthy();
    expect(fetchMock.mock.calls.some(([u]) => String(u).endsWith('/close'))).toBe(false);
  }, 30_000);
});

it('a chart shows a day that stands alone, and says when there is nothing', () => {
  const draw = (values: (number | null)[]) => <LineChart title="Use" x={['a', 'b', 'c']} series={[{ key: 's', label: 'S', values }]} locale="en" formatX={(v) => v} />;
  const { container, rerender } = render(draw([null, 5, null]));
  expect(container.querySelectorAll('circle')).toHaveLength(1);
  rerender(draw([4, 5, 6]));
  expect(container.querySelectorAll('circle')).toHaveLength(0);
  rerender(draw([null, null, null]));
  expect(screen.getByText('Use: no data')).toBeTruthy();
});

it('a chart leaves out the date in the middle when three do not fit side by side', () => {
  const draw = (length: number) => <LineChart title="Use" x={['a', 'b', 'c']} series={[{ key: 's', label: 'S', values: [1, 2, 3] }]} locale="en" formatX={(v) => v.repeat(length)} />;
  const dates = (box: HTMLElement) => [...box.querySelectorAll('svg text')].map((el) => el.textContent![0]).filter((c) => 'abc'.includes(c!));
  const { container, rerender } = render(draw(6));
  expect(dates(container)).toEqual(['a', 'b', 'c']);
  rerender(draw(40));
  expect(dates(container)).toEqual(['a', 'c']);
});
