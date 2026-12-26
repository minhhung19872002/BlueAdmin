import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App } from 'antd';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import type { Me } from '../api/me';
import { UserPicker } from '../components/UserPicker';
import i18n from '../i18n';
import { readDraft } from '../lib/addUserDraft';
import { toggleStep } from '../lib/offboardingSelection';
import { reasonText } from '../lib/reasonText';
import { countryCode, countryCodePattern, followName, localPartPattern } from '../lib/userForm';
import { AddUserWizard } from '../modules/users/AddUserWizard';
import { ContactsPage } from '../modules/users/ContactsPage';
import { GuestsPage } from '../modules/users/GuestsPage';
import { OffboardingWizard } from '../modules/users/OffboardingWizard';
import { OperationProgress } from '../modules/users/OperationProgress';

const me = { sub: 'me', locale: 'en', timeZone: 'UTC', permissions: ['UsersRead', 'UsersWrite'] } as unknown as Me;

/** Answers by path (the longest that fits); anything else fails with 500. */
function serve(routes: Record<string, unknown>) {
  return vi.spyOn(globalThis, 'fetch').mockImplementation((input) => {
    const url = String(input);
    const hit = Object.keys(routes).filter((k) => url.startsWith(k)).sort((a, b) => b.length - a.length)[0];
    const body = hit ? routes[hit] : undefined;
    return Promise.resolve(body === undefined ? new Response('{"code":"http_500"}', { status: 500 }) : new Response(JSON.stringify(body), { status: 200 }));
  });
}

const show = (ui: ReactNode, client = new QueryClient({ defaultOptions: { queries: { retry: false } } })) =>
  render(
    <App>
      <QueryClientProvider client={client}>
        <MemoryRouter>{ui}</MemoryRouter>
      </QueryClientProvider>
    </App>,
  );

const ok = (value: unknown) => ({ state: 'Ok', ok: true, system: 'ID', value });
const box = (label: string) => screen.getByLabelText<HTMLInputElement>(label);
const type = (label: string, value: string) => fireEvent.change(box(label), { target: { value } });
// A button that was loading keeps its icon's name in jsdom (no animation ends here): match the end of the name.
const button = (name: string) => screen.getByRole<HTMLButtonElement>('button', { name: new RegExp(`${name}$`) });
const press = (name: string) => fireEvent.click(button(name));

beforeAll(async () => {
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  globalThis.ResizeObserver ??= class {
    observe() {}
    unobserve() {}
    disconnect() {}
  };
  await i18n.changeLanguage('en');
});
afterEach(() => {
  vi.restoreAllMocks();
  sessionStorage.clear();
});

describe('offboarding steps', () => {
  const steps = [
    { key: 'a', requires: [], conflicts: [] },
    { key: 'b', requires: ['a'], conflicts: [] },
    { key: 'c', requires: ['b'], conflicts: ['x'] },
    { key: 'x', requires: [], conflicts: [] },
    { key: 'y', requires: ['x'], conflicts: [] },
  ];
  const toggle = (selected: string[], key: string, on: boolean) => [...toggleStep(steps, new Set(selected), key, on)].sort();

  it('clears every step that needs the cleared one, however far', () => {
    expect(toggle(['a', 'b', 'c', 'x'], 'a', false)).toEqual(['x']);
    expect(toggle(['a', 'b', 'c'], 'c', false)).toEqual(['a', 'b']);
  });

  it('brings what a step needs, and clears conflicts declared on either side with their dependents', () => {
    expect(toggle([], 'c', true)).toEqual(['a', 'b', 'c']);
    expect(toggle(['x', 'y'], 'c', true)).toEqual(['a', 'b', 'c']);
    expect(toggle(['a', 'b', 'c'], 'x', true)).toEqual(['a', 'b', 'x']);
  });

  it('ends when two steps require each other', () => {
    const loop = [{ key: 'p', requires: ['q'], conflicts: [] }, { key: 'q', requires: ['p'], conflicts: [] }];
    expect([...toggleStep(loop, new Set(), 'p', true)].sort()).toEqual(['p', 'q']);
    expect(toggleStep(loop, new Set(['p', 'q']), 'p', false).size).toBe(0);
  });
});

describe('user form rules', () => {
  it('takes whole country codes only', () => {
    expect(countryCode('vn1')).toBe('VN');
    expect(countryCodePattern.test('V')).toBe(false);
    expect(countryCodePattern.test('VN')).toBe(true);
  });

  it('takes the user names the server takes', () => {
    for (const good of ['a', 'an.nguyen', "o'neil+1", 'A'.repeat(64)]) expect(localPartPattern.test(good)).toBe(true);
    for (const bad of ['', '.an', 'an.', 'an..b', 'an b', 'A'.repeat(65)]) expect(localPartPattern.test(bad)).toBe(false);
  });

  it('leaves a display name typed by hand alone', () => {
    expect(followName(undefined, '', 'Tran An')).toBe('Tran An');
    expect(followName('Tran An', 'Tran An', 'Tran Anh')).toBe('Tran Anh');
    expect(followName('An (Sales)', 'Tran An', 'Tran Anh')).toBe('An (Sales)');
  });
});

describe('reason of a failed item', () => {
  it('never shows the raw code of a state', () => {
    expect(reasonText(i18n.t, 'Unavailable')).toBe('BlueID is not responding');
    expect(reasonText(i18n.t, 'upn_taken')).toContain('already used');
    expect(reasonText(i18n.t, null)).toBe('');
  });

  it('reads the license part of an added person', () => {
    const t = vi.fn((key: string, o?: Record<string, unknown>) => (key === 'operation.licenseFailed' ? `${String(o!.sku)}=${String(o!.reason)}` : key)) as unknown as typeof i18n.t;
    expect(reasonText(t, 'license_failed mail.standard:license_seats_exhausted chat.standard:Unavailable')).toBe(
      'mail.standard=error.license_seats_exhausted chat.standard=state.Unavailable',
    );
  });
});

describe('add-user draft', () => {
  const basics = { displayName: 'An', userNameLocalPart: 'an', domain: 'acme.test', passwordMode: 'auto', forceChange: true };
  const read = (draft: unknown) => {
    sessionStorage.setItem('ba-add-user-draft', JSON.stringify({ at: Date.now(), draft }));
    return readDraft();
  };
  it('is dropped when it does not have the expected shape', () => {
    const good = { basics, licenses: [], profile: {}, roles: [] };
    expect(read(good)).toEqual(good);
    for (const bad of [null, {}, { ...good, licenses: 'mail' }, { ...good, roles: undefined }, { ...good, basics: {} }, { ...good, plansOff: { a: 'b' } }, { ...good, profile: { office: {} } }]) {
      expect(read(bad)).toBeUndefined();
    }
  });
});

describe('screens', () => {
  it('says that the guests could not be read instead of "no guests"', async () => {
    serve({});
    show(<GuestsPage me={me} />);
    expect(await screen.findByRole('alert')).toBeTruthy();
    expect(screen.queryByRole('table')).toBeNull();
  }, 30_000);

  it('says that the progress of an operation could not be read', async () => {
    serve({});
    show(<OperationProgress id="op1" onClose={() => undefined} />);
    expect(await screen.findByRole('alert')).toBeTruthy();
    expect(screen.queryByText('Loading…')).toBeNull();
  }, 30_000);

  it('loads the lists behind it again when an operation is done', async () => {
    serve({ '/api/operations/op1': { id: 'op1', kind: 'users.bulk.delete', state: 'Succeeded', total: 1, done: 1, failed: 0, items: [] } });
    const client = new QueryClient();
    client.setQueryData(['users', {}], []);
    show(<OperationProgress id="op1" onClose={() => undefined} />, client);
    await waitFor(() => expect(client.getQueryState(['users', {}])?.isInvalidated).toBe(true));
  }, 30_000);

  it('says that the search failed in the people picker', async () => {
    serve({ '/api/users?': { users: { state: 'Unavailable', ok: false, system: 'ID' }, nextCursor: null, count: null } });
    show(<UserPicker label="Person" onChange={() => undefined} />);
    fireEvent.mouseDown(screen.getByRole('combobox'));
    type('Person', 'an');
    expect((await screen.findAllByText('Something went wrong')).length).toBeGreaterThan(0);
    expect(screen.queryByText('No results')).toBeNull();
  }, 30_000);

  it('opens a second contact with its own values after the first was typed in', async () => {
    const contact = (id: string, displayName: string) => ({ id, displayName, email: `${id}@x.test`, givenName: null, familyName: null, company: null, jobTitle: null, phone: null, hiddenFromDirectory: false, createdAt: null, etag: '1' });
    serve({ '/api/contacts': { contacts: ok([contact('a', 'Ana'), contact('b', 'Bob')]), nextCursor: null, canEdit: true, adminCenterUrl: null } });
    show(<ContactsPage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Edit Ana' }));
    type('Display name', 'Ana changed');
    press('Cancel');
    fireEvent.click(await screen.findByRole('button', { name: 'Discard' }));
    await waitFor(() => expect(screen.queryByLabelText('Display name')).toBeNull());
    press('Edit Bob');
    await waitFor(() => expect(box('Display name').value).toBe('Bob'));
  }, 30_000);

  it('keeps what was typed in the wizard on the way back, and starts empty for another person', async () => {
    const fetchMock = serve({
      '/api/users/domains': ok([{ name: 'acme.test', unicodeName: null, isDefault: true, verified: true }]),
      '/api/users/license-options': { options: [], seats: ok([]) },
      '/api/users/templates': [],
      '/api/users/capabilities': { setPassword: { available: true, awaitingRequest: null }, roles: { available: true, awaitingRequest: null } },
      '/api/users/u1/provisioning': [],
      '/api/users': { user: { id: 'u1', displayName: 'An (Sales)', userPrincipalName: 'an@acme.test' }, steps: [], provisioningProducts: [], password: 'shown-once' },
    });
    show(<AddUserWizard me={me} onClose={() => undefined} onOpenUser={() => undefined} />);
    await waitFor(() => expect(button('Next').disabled).toBe(false));
    type('Last name', 'Tran');
    type('First name', 'An');
    expect(box('Display name').value).toBe('Tran An');
    type('Display name', 'An (Sales)');
    type('User name', 'an');
    press('Next');
    await screen.findByText(/Choose the products/);
    // The location stands with the licenses, as in the Microsoft 365 admin center.
    type('Usage location (country code)', 'v');
    press('Next');
    expect(await screen.findByText('Use a two-letter country code, such as VN.')).toBeTruthy();
    type('Usage location (country code)', 'vn');
    press('Next');
    await waitFor(() => expect(box('Job title')).toBeTruthy());
    type('Job title', 'Lead');
    type('Mobile phone', '0900');
    press('Back');
    await screen.findByText(/Choose the products/);
    press('Back');
    await waitFor(() => expect(box('First name').value).toBe('An'));
    type('First name', 'Anh');
    expect(box('Display name').value).toBe('An (Sales)');
    press('Next');
    await screen.findByText(/Choose the products/);
    press('Next');
    await waitFor(() => expect(box('Job title').value).toBe('Lead'));
    press('Next');
    fireEvent.click(await screen.findByRole('button', { name: 'Finish adding' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Add another user' }));
    const sent = fetchMock.mock.calls.find(([, init]) => init?.method === 'POST')!;
    expect(JSON.parse(String(sent[1]!.body))).toMatchObject({ displayName: 'An (Sales)', givenName: 'Anh', jobTitle: 'Lead', usageLocation: 'VN' });
    await waitFor(() => expect(box('Display name').value).toBe(''));
    expect(box('User name').value).toBe('');
    expect(box('First name').value).toBe('');
  }, 60_000);

  it('shows the manager as the owner of a converted mailbox, and lets the admin clear it', async () => {
    serve({
      '/api/users/u1/offboarding': {
        userId: 'u1', displayName: 'An', userPrincipalName: 'an@acme.test', managerId: 'm1', managerName: 'Binh',
        directory: [{ id: 'convertToShared', defaultSelected: true, capability: { available: true, awaitingRequest: null }, count: null }],
        products: [],
      },
    });
    show(<OffboardingWizard me={me} userId="u1" onClose={() => undefined} />);
    expect(await screen.findByText('Binh')).toBeTruthy();
    fireEvent.mouseDown(document.querySelector('.ant-select-clear')!);
    fireEvent.click(document.querySelector('.ant-select-clear')!);
    await waitFor(() => expect(screen.queryByText('Binh')).toBeNull());
  }, 30_000);
});
