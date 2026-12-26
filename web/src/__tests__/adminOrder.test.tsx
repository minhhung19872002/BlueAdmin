import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App } from 'antd';
import type { ReactNode } from 'react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import type { Me } from '../api/me';
import i18n from '../i18n';
import { HealthPage } from '../modules/health/HealthPage';
import { MessagesPage } from '../modules/messages/MessagesPage';
import { OrgSettingsHeader } from '../modules/settings/OrgSettingsHeader';
import { DomainsPage } from '../modules/setup/DomainsPage';

const me = { locale: 'en', timeZone: 'Asia/Ho_Chi_Minh', navigation: [], units: [], roles: [], permissions: ['HealthRead', 'MessagesRead'], prefs: {} } as unknown as Me;
const ok = (value: unknown) => ({ ok: true, value, state: 'Ok', system: 'ID' });
let writes: { url: string; body: unknown }[];

const serve = (answers: Record<string, unknown>) =>
  vi.spyOn(globalThis, 'fetch').mockImplementation((input, init) => {
    const url = String(input);
    if (init?.method && init.method !== 'GET') {
      writes.push({ url, body: JSON.parse(String(init.body)) });
      return Promise.resolve(new Response('{}', { status: 200 }));
    }
    const key = Object.keys(answers).filter((k) => url.startsWith(k)).sort((a, b) => b.length - a.length)[0];
    return Promise.resolve(new Response(JSON.stringify(key ? answers[key] : { code: 'internal_error' }), { status: key ? 200 : 500 }));
  });
const show = (page: ReactNode, path = '/', route = '*') =>
  render(
    <App>
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter initialEntries={[path]}><Routes><Route path={route} element={page} /></Routes></MemoryRouter>
      </QueryClientProvider>
    </App>,
  );
const headers = (region: string) => [...screen.getByRole('region', { name: region }).querySelectorAll('thead th')].map((x) => x.textContent);

beforeEach(async () => {
  writes = [];
  localStorage.clear();
  await i18n.changeLanguage('en');
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  globalThis.ResizeObserver ??= class { observe() {} unobserve() {} disconnect() {} } as unknown as typeof ResizeObserver;
});
afterEach(() => vi.restoreAllMocks());

/** What an admin who knows the Microsoft 365 admin center expects first (docs/11, sections 9, 10 and 15). */
describe('pages in the order of the Microsoft 365 admin center', () => {
  it('service health: what to act on, active issues, then the status of the services', async () => {
    const issue = (id: string, origin: string) => ({ id, origin, service: 'MAIL', classification: 'Advisory', status: 'Investigating', title: `Issue ${id}`, impact: '', startAt: '2026-12-25T00:00:00Z', endAt: null, lastUpdatedAt: '2026-12-25T00:00:00Z', autoDetected: false, affectedTenants: null, updates: [] });
    serve({
      '/api/health': { generatedAt: '2026-12-26T00:00:00Z', services: [{ service: 'MAIL', name: 'BlueMail', status: 'Healthy', openIncidents: 1, components: [] }], open: [issue('a', 'Organization'), issue('b', 'Service')], history: [] },
    });
    show(<HealthPage me={me} />);
    await screen.findByText('Issue a');
    expect(screen.getAllByRole('heading', { level: 2 }).map((h) => h.textContent)).toEqual(['Issues for your organization to act on', 'Active issues', 'Service status']);
    expect(headers('Active issues')).toEqual(['Issue title', 'Issue type', 'Service', 'Status', 'Last updated', 'Issue ID']);
  }, 30_000);

  it('message center: the columns, and a star on each row', async () => {
    const post = { id: '0a1b2c3d-0000-0000-0000-000000000000', title: 'New sign-in page', services: ['ID'], tags: [], category: 'PlanForChange', actBy: null, publishedAt: '2026-12-20T00:00:00Z', updatedAt: '2026-12-21T00:00:00Z', rollout: null, read: false, favorite: false, archived: false };
    serve({ '/api/messages?': { items: [post], total: 1, unread: 1 } });
    show(<MessagesPage me={me} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Add to favorites: New sign-in page' }));
    expect(headers('Table').slice(1)).toEqual(['Title', 'Favorite', 'Services', 'Last updated', 'Message ID', 'Act by', 'Status for your org']);
    await waitFor(() => expect(writes[0]?.body).toMatchObject({ ids: [post.id], favorite: true }));
  }, 30_000);

  it('Org settings is one page with three tabs', () => {
    serve({ '/api/settings/services': [] });
    show(<OrgSettingsHeader page="security" />);
    expect(screen.getByRole('heading', { level: 1 }).textContent).toBe('Org settings');
    // The title of the browser tab still tells the three apart (WCAG 2.4.2).
    expect(screen.getByRole('heading', { level: 1 }).dataset.title).toBe('Security & privacy – Org settings');
    expect(screen.getAllByRole('tab').map((x) => x.textContent)).toEqual(['Services', 'Security & privacy', 'Organization profile']);
    expect(screen.getByRole('tab', { selected: true }).textContent).toBe('Security & privacy');
  });

  it.each([
    ['not verified yet', false, 0, 'Verify you own it'],
    ['with a record missing', true, 1, 'Add DNS records'],
    ['with nothing left to do', true, 0, undefined],
  ])('a domain %s says where its setup stands', async (_, verified, missing, step) => {
    serve({
      '/api/domains': { domains: ok([{ name: 'a.test', unicodeName: null, verified, isDefault: false, supportedServices: [] }]), capabilities: Object.fromEntries(['add', 'verify', 'chooseServices', 'setDefault', 'remove'].map((k) => [k, { available: false, awaitingRequest: null }])), platform: null },
      '/api/domains/a.test/records': { domain: 'a.test', services: [], records: [], sources: [], ok: 2, missing, mismatch: 0, unknown: 0 },
    });
    show(<DomainsPage />, '/setup/domains/a.test', '/setup/domains/:domain');
    await screen.findByText(new RegExp(`${missing} missing`));
    if (!step) return expect(screen.queryByRole('region', { name: 'Domain setup' })).toBeNull();
    const steps = await screen.findByRole('region', { name: 'Domain setup' });
    expect(steps.querySelector('.ant-steps-item-active')?.textContent).toContain(step);
  }, 30_000);
});
