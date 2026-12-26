import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App } from 'antd';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { meKey, type Me } from '../api/me';
import { NotificationBell } from '../components/NotificationBell';
import i18n from '../i18n';
import { DomainsPage } from '../modules/setup/DomainsPage';
import { MigrationPage } from '../modules/setup/MigrationPage';
import { SupportThread } from '../modules/support/SupportThread';
import { ContactImport } from '../modules/users/ContactImport';
import { ImportUsers } from '../modules/users/ImportUsers';
import { OperationProgress } from '../modules/users/OperationProgress';

const me = { sub: 'me', locale: 'en', timeZone: 'UTC', permissions: ['SupportRead'], isSupportSession: false } as unknown as Me;
const ok = (value: unknown) => ({ ok: true, state: 'Ok', system: 'ID', value });
const no = { available: false, awaitingRequest: null };

const operation = { id: 'o1', kind: 'import', state: 'Succeeded', total: 1, done: 1, failed: 0, items: [], createdAt: '2026-12-26T00:00:00Z', finishedAt: null };
const batch = { id: 'b1', name: 'Wave 1', connectionId: 'c1', kind: 'M365', workloads: ['MAIL'], status: 'DONE', counts: { users: 1, queued: 0, running: 0, done: 1, failed: 0, cancelled: 0, notStarted: 0 }, runs: 1, lastRunAt: null, createdAt: '2026-12-26T00:00:00Z' };
const person = { sourceAddress: 'a@old.test', userId: 'u1', targetEmail: 'a@b.test', jobId: 'j1', status: 'DONE', total: 2, imported: 1, skipped: 0, failed: 1, error: null, current: null, startedAt: null, finishedAt: null, report: { workloads: { MAIL: { imported: 1, updated: 0, skipped: 0, failed: 1, error: null } }, unmapped: [], unmappedTotal: 0 } };
const reads: Record<string, unknown> = {
  '/api/operations/o1': operation,
  '/api/notifications': { unreadPosts: 0, posts: [], operations: [operation] },
  '/api/users/license-options': { options: [], seats: ok([]) },
  '/api/domains': { domains: ok([]), platform: null, capabilities: { add: no, verify: no, chooseServices: no, setDefault: no, remove: no } },
  '/api/domains/b.test/records': { domain: 'b.test', services: [], records: [], sources: [], ok: 0, missing: 0, mismatch: 0, unknown: 0 },
  '/api/migration': { connections: ok({ items: [] }), batches: ok({ items: [batch] }), nextCursor: null },
  '/api/migration/batches/b1': { batch, users: [person] },
  '/api/support/requests/r1': { id: 'r1', number: 'SR-1', title: 'Mail', description: 'x', service: 'MAIL', kind: 'Question', severity: 'C', status: 'New', contact: { name: 'A', email: 'a@b.test' }, createdAt: '2026-12-26T00:00:00Z', attachments: [{ id: 'f1', fileName: 'log.txt', size: 3 }], messages: [], nudge: null },
};
/** Pages answer; the file itself is refused. */
let file: string;
let asked: number;
beforeEach(() => {
  asked = 0;
  vi.spyOn(globalThis, 'fetch').mockImplementation((input) => {
    const url = String(input);
    if (url === file) {
      asked++;
      return Promise.resolve(new Response('{"code":"forbidden"}', { status: 403 }));
    }
    const hit = Object.keys(reads).filter((k) => url.startsWith(k)).sort((a, b) => b.length - a.length)[0];
    return Promise.resolve(hit ? new Response(JSON.stringify(reads[hit]), { status: 200 }) : new Response('{"code":"http_500"}', { status: 500 }));
  });
});
beforeAll(async () => {
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  globalThis.ResizeObserver ??= class { observe() {} unobserve() {} disconnect() {} } as unknown as typeof ResizeObserver;
  await i18n.changeLanguage('en');
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

function show(ui: ReactNode, path = '/') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  client.setQueryData(meKey, me);
  render(
    <App>
      <QueryClientProvider client={client}>
        <MemoryRouter initialEntries={[path]}>{ui}</MemoryRouter>
      </QueryClientProvider>
    </App>,
  );
}
const nothing = () => undefined;

const links: [string, string, () => unknown][] = [
  ['results of an operation', '/api/operations/o1/results.csv', () => show(<OperationProgress id="o1" onClose={nothing} />)],
  ['results in the notifications', '/api/operations/o1/results.csv', () => {
    show(<NotificationBell />);
    fireEvent.click(screen.getByRole('button', { name: /^Notifications/ }));
  }],
  ['template of users', '/api/users/import/template', () => show(<ImportUsers onClose={nothing} />)],
  ['template of contacts', '/api/contacts/import/template', () => show(<ContactImport open onClose={nothing} run={() => Promise.reject(new Error())} />)],
  ['DNS records', '/api/domains/b.test/records.txt', () => show(<Routes><Route path="/setup/domains/:domain" element={<DomainsPage />} /></Routes>, '/setup/domains/b.test')],
  ['migration errors', '/api/migration/batches/b1/jobs/j1/errors.csv', async () => {
    show(<MigrationPage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Wave 1' }));
    await screen.findByText('a@old.test');
    fireEvent.click(document.querySelector('.ant-table-row-expand-icon')!);
  }],
  ['attachment of a support request', '/api/support/requests/r1/attachments/f1', () => show(<SupportThread me={me} id="r1" operator={false} onClose={nothing} />)],
];

it.each(links)('a refused file is a message on the page, and the link stays a link: %s', async (_, href, open) => {
  file = href;
  await open();
  const link = await waitFor(() => {
    const found = screen.getAllByRole('link').find((a) => a.getAttribute('href') === href);
    expect(found).toBeTruthy();
    return found!;
  });
  // A click with Ctrl is the browser's; a plain one stays on the page.
  expect(fireEvent.click(link, { ctrlKey: true })).toBe(true);
  expect(asked).toBe(0);
  expect(fireEvent.click(link)).toBe(false);
  expect(await screen.findByText(/You don't have permission/)).toBeTruthy();
  expect(asked).toBe(1);
}, 30_000);
