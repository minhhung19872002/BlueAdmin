import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen } from '@testing-library/react';
import { App } from 'antd';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import type { Me } from '../api/me';
import i18n from '../i18n';
import { OperatorIncidentsPage } from '../modules/operator/OperatorPages';
import { UserUsageTab } from '../modules/users/UserUsageTab';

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


it('reads the text of an incident when the operator opens it', async () => {
  const row = { id: 'aaaaaaaa-0000', service: 'MAIL', title: 'Slow mail', status: 'Investigating', classification: 'Incident', impact: null, startAt: '2026-01-01T00:00:00Z', endAt: null,
    autoDetected: false, isOpen: true, lastUpdatedAt: '2026-01-01T00:00:00Z', origin: 'Platform', updates: null, affectedTenants: null };
  serve({
    '/api/operator/incidents': { services: [], open: [row], history: [], generatedAt: '2026-01-01T00:00:00Z' },
    '/api/operator/incidents/aaaaaaaa-0000': { ...row, impact: 'Mail arrives late', updates: [{ at: '2026-01-01T00:00:00Z', text: 'We are looking', status: 'Investigating' }] },
  });
  show(<OperatorIncidentsPage me={me} />);
  fireEvent.click(await screen.findByRole('button', { name: 'Slow mail' }));
  expect(await screen.findByText('Mail arrives late')).toBeTruthy();
  expect(screen.getByText('We are looking')).toBeTruthy();
});

it('does not say "no activity" when the report was not read to its end', async () => {
  const report = (name: string, partial: boolean) => ({ name, titleKey: null, title: name, columns: [], row: null, partial });
  serve({ '/api/users/u1/usage': { period: 'D30', concealed: false, products: [{ product: 'MAIL', name: 'BlueMail', reports: ok([report('whole', false), report('long', true)]) }] } });
  show(<UserUsageTab me={me} userId="u1" />);
  expect(await screen.findByText(/^Not found in the part of this report that was read/)).toBeTruthy();
  expect(screen.getAllByText('No activity in this period')).toHaveLength(1);
});
