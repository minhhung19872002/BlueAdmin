import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { App } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import type { HomeCard, Me } from '../api/me';
import i18n from '../i18n';
import { HomePage } from '../modules/home/HomePage';

const layout = (...hidden: string[]): HomeCard[] => ['users', 'health', 'support'].map((key) => ({ key, visible: !hidden.includes(key) }));
const meWith = (homeLayout: HomeCard[], simplifiedView = false) =>
  ({ locale: 'en', timeZone: 'Asia/Ho_Chi_Minh', displayName: 'An', navigation: [], units: [], roles: [], permissions: ['UsersRead', 'UsersWrite', 'HealthRead', 'SupportRead'], prefs: { homeLayout, simplifiedView, pinnedNav: [], dismissedActions: [] } }) as unknown as Me;

let saved: { homeLayout: HomeCard[]; simplifiedView: boolean }[];
const show = (me: Me) =>
  render(
    <App>
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter><HomePage me={me} /></MemoryRouter>
      </QueryClientProvider>
    </App>,
  );
const more = (card: string) => screen.findByRole('button', { name: `More options: ${card}` });

beforeEach(async () => {
  await i18n.changeLanguage('en');
  saved = [];
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  globalThis.ResizeObserver ??= class { observe() {} unobserve() {} disconnect() {} } as unknown as typeof ResizeObserver;
  vi.spyOn(globalThis, 'fetch').mockImplementation((_, init) => {
    if (init?.method === 'PUT') {
      saved.push(JSON.parse(String(init.body)));
      return Promise.resolve(new Response(String(init.body), { status: 200 }));
    }
    return Promise.resolve(new Response(JSON.stringify({ code: 'internal_error' }), { status: 500 }));
  });
});
afterEach(() => vi.restoreAllMocks());

describe('home', () => {
  it("removes and moves a card from the card's own menu", async () => {
    show(meWith(layout()));
    fireEvent.click(await more('Service health'));
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Move up' }));
    await waitFor(() => expect(saved.at(-1)?.homeLayout.map((c) => c.key)).toEqual(['health', 'users', 'support']));
    fireEvent.click(await more('Users'));
    fireEvent.click((await screen.findAllByRole('menuitem', { name: 'Remove' })).at(-1)!);
    await waitFor(() => expect(saved.at(-1)?.homeLayout.find((c) => c.key === 'users')?.visible).toBe(false));
  }, 30_000);

  it('puts a card back from "Add cards"', async () => {
    show(meWith(layout('support')));
    expect(screen.queryByRole('button', { name: 'More options: Support' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: /Add cards$/ }));
    fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Add the card Support' }));
    await waitFor(() => expect(saved.at(-1)?.homeLayout.every((c) => c.visible)).toBe(true));
  }, 30_000);

  it('the simplified view has the everyday lists instead of the cards, and changes back in place', async () => {
    show(meWith(layout(), true));
    expect(screen.getByRole('region', { name: 'Everyday tasks' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: /More options/ })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: /Simplified view/ }));
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Dashboard view' }));
    await waitFor(() => expect(saved.at(-1)?.simplifiedView).toBe(false));
  }, 30_000);
});
