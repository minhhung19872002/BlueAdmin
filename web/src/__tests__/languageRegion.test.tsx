import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App } from 'antd';
import type { Me } from '../api/me';
import { LanguageRegion } from '../components/LanguageRegion';
import '../i18n';

const me = { locale: 'en', timeZone: 'Europe/Paris', prefs: { locale: null, timeZone: null, pinnedNav: ['users.active'] } } as unknown as Me;

describe('Language and time zone', () => {
  beforeAll(() => {
    window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  });
  afterEach(() => vi.restoreAllMocks());

  it("saves this device's time zone with the other preferences unchanged", async () => {
    vi.spyOn(Intl.DateTimeFormat.prototype, 'resolvedOptions').mockReturnValue({ timeZone: 'Asia/Saigon', locale: 'en' } as Intl.ResolvedDateTimeFormatOptions);
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response('{}', { status: 200 }));
    const onClose = vi.fn();
    render(
      <App>
        <QueryClientProvider client={new QueryClient()}>
          <LanguageRegion me={me} onClose={onClose} />
        </QueryClientProvider>
      </App>,
    );
    fireEvent.click(await screen.findByRole('button', { name: "Use this device's time zone: Asia/Ho Chi Minh" }));
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(onClose).toHaveBeenCalled());
    const [url, init] = fetchMock.mock.calls[0]!;
    expect(url).toBe('/api/me/prefs');
    expect(JSON.parse(String(init!.body))).toEqual({ locale: 'en', timeZone: 'Asia/Ho_Chi_Minh', pinnedNav: ['users.active'] });
  }, 30_000);
});
