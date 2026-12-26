import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { App } from 'antd';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router-dom';
import type { Me } from '../api/me';
import i18n from '../i18n';
import en from '../i18n/en.json';
import viTexts from '../i18n/vi.json';
import { antdLocales } from '../lib/antdLocale';
import { actionCode, actionName } from '../lib/auditActions';
import { OwnerlessPolicyCard } from '../modules/groups/OwnerlessPolicyCard';
import { AuditPage } from '../modules/reports/AuditPage';
import { SecurityOverviewPage } from '../modules/reports/SecurityOverviewPage';

const me = { sub: 'me', locale: 'en', timeZone: 'UTC', units: [], permissions: ['ReportsRead', 'AuditRead'], prefs: {} } as unknown as Me;

/** Every action code the server records: the first argument of new AuditInfo(…) and RecordAsync(…), and AdminAction's Action. */
function recorded(): { codes: Set<string>; unread: string[] } {
  const src = join(__dirname, '..', '..', '..', 'src');
  const sources = readdirSync(src, { recursive: true, encoding: 'utf8' })
    .filter((f) => f.endsWith('.cs') && !/(^|[\\/])(bin|obj|Migrations)[\\/]/.test(f))
    .map((f) => readFileSync(join(src, f), 'utf8'));
  const all = sources.join('\n');
  const strings = (text: string) => [...text.matchAll(/"([^"]*)"/g)].map((m) => m[1]!);
  const oneOf = (pattern: RegExp) => [...all.matchAll(pattern)].map((m) => m[1]!);
  // What the parts written as variables can be.
  const images = strings([...all.matchAll(/r\.Kind is not \(([^)]*)\)\) throw AppException\.NotFound\("image_not_found"/g)].map((m) => m[1]).join());
  const policies = [...oneOf(/\["([a-z-]+)"\] = new HashSet<string>/g), ...oneOf(/public const string Kind = "([a-z-]+)";/g)];
  const steps = (/enum OrgMessageStep\s*\{([^}]*)\}/.exec(all)?.[1] ?? '').split(',').map((s) => s.trim().toLowerCase()).filter(Boolean);
  const composed: Record<string, string[]> = {
    'base64 is null ? "org.branding." + kind + ".remove" : "org.branding." + kind + ".set"': images.flatMap((k) => [`org.branding.${k}.remove`, `org.branding.${k}.set`]),
    '"org.theme." + kind + (base64 is null ? ".remove" : ".set")': images.filter((k) => k !== 'background').flatMap((k) => [`org.theme.${k}.remove`, `org.theme.${k}.set`]),
    '"policy." + kind + ".update"': policies.map((k) => `policy.${k}.update`),
    '"orgMessage." + r.Step.ToString().ToLowerInvariant()': steps.map((s) => `orgMessage.${s}`),
  };
  const codes = new Set<string>();
  const unread: string[] = [];
  for (const m of all.matchAll(/new AuditInfo\(|\.RecordAsync\(|new AdminAction\b[^;]*?\bAction = /g)) {
    let [depth, quoted, end] = [0, false, m.index + m[0].length];
    for (const start = end; end < all.length; end++) {
      const c = all[end]!;
      if (c === '"') quoted = !quoted;
      if (quoted) continue;
      if (depth === 0 && /[,)}]/.test(c) && end > start) break;
      if (/[([{]/.test(c)) depth++;
      if (/[)\]}]/.test(c)) depth--;
    }
    const code = all.slice(m.index + m[0].length, end).trim();
    // The recorder and the gateway pass on what they were given.
    if (code === 'action' || code === 'info.Action') continue;
    const known = composed[code] ?? (/[+$]/.test(code) ? [] : strings(code));
    if (known.length === 0) unread.push(code);
    known.forEach((k) => codes.add(k));
  }
  return { codes, unread };
}

const row = (over: object) => ({ id: 'a', service: 'ADMIN', occurredAt: '2026-12-26T01:00:00Z', actorType: 'user', actorId: 'u', actorName: 'An', action: 'network.locations.update', actionLabel: null, targetType: null, targetId: null, targetName: null, result: 'SUCCESS', ip: null, details: {}, ...over });
const serve = (answers: Record<string, unknown>) =>
  vi.spyOn(globalThis, 'fetch').mockImplementation((url, init) => {
    const key = Object.keys(answers).filter((k) => (k.startsWith('/') ? String(url) : `${init?.method ?? 'GET'} ${String(url)}`).startsWith(k)).sort((a, b) => b.length - a.length)[0];
    return Promise.resolve(new Response(JSON.stringify(key ? answers[key] : { code: 'internal_error' }), { status: key ? 200 : 500 }));
  });
const show = (page: ReactNode) =>
  render(
    <App>
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <MemoryRouter>{page}</MemoryRouter>
      </QueryClientProvider>
    </App>,
  );

beforeAll(() => {
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
  globalThis.ResizeObserver ??= class { observe() {} unobserve() {} disconnect() {} } as unknown as typeof ResizeObserver;
});
afterEach(async () => {
  cleanup();
  vi.restoreAllMocks();
  await act(() => i18n.changeLanguage('en'));
});

describe('names of recorded actions', () => {
  it('every action code of the server has one', () => {
    const { codes, unread } = recorded();
    // An action built in a new way: say above which codes it gives.
    expect(unread).toEqual([]);
    expect(codes.size).toBeGreaterThan(150);
    expect([...codes].filter((c) => !(c in en.audit.name)).sort()).toEqual([]);
  }, 60_000);

  it('are different from each other, so that a picked name is one action', () => {
    for (const texts of [en, viTexts]) {
      const names = Object.values(texts.audit.name).map((n) => n.toLowerCase());
      expect(names.filter((n, i) => names.indexOf(n) !== i)).toEqual([]);
    }
  });

  it("leave a product's own label, and codes nobody named, as they are", () => {
    expect(actionName(i18n.t, row({}))).toBe('Updated office locations');
    expect(actionName(i18n.t, row({ action: 'user.delete' }))).toBe('Deleted a user');
    expect(actionName(i18n.t, row({ action: 'user.delete.permanent' }))).toBe('Permanently deleted a user');
    expect(actionName(i18n.t, row({ service: 'MAIL', action: 'user.create', actionLabel: 'Mailbox added' }))).toBe('Mailbox added');
    expect(actionName(i18n.t, row({ service: 'ID', action: 'user.create' }))).toBe('user.create');
    expect(actionName(i18n.t, row({ action: 'brand.new' }))).toBe('brand.new');
  });

  it('are turned into the code to search for, whatever the language they were picked in', () => {
    expect(actionCode(' updated office locations ')).toBe('network.locations.update');
    expect(actionCode('Sửa danh sách văn phòng')).toBe('network.locations.update');
    expect(actionCode(' user. ')).toBe('user.');
    expect(actionCode(undefined)).toBe('');
  });
});

describe('the audit log', () => {
  it('names actions, keeps the code in the details, and finds by name or by code', async () => {
    const fetchMock = serve({ '/api/audit/search': { items: [row({})], sources: [], nextCursor: null } });
    const asked = () => new URL(String(fetchMock.mock.calls.at(-1)![0]), 'https://localhost').searchParams.get('action');
    show(<AuditPage me={me} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Updated office locations' }));
    expect(within(await screen.findByRole('dialog')).getByText('network.locations.update')).toBeTruthy();

    const box = screen.getByRole('combobox', { name: /^Action/ });
    fireEvent.mouseDown(box);
    fireEvent.change(box, { target: { value: 'idle' } });
    fireEvent.click(await screen.findByText('Updated the idle session timeout', { selector: '.ant-select-item-option-content' }));
    fireEvent.click(screen.getByRole('button', { name: 'Search' }));
    await waitFor(() => expect(asked()).toBe('setting.idleTimeout.update'));

    // Enter in the box must not swap what was typed for the first name in the list.
    fireEvent.change(box, { target: { value: 'user.' } });
    fireEvent.keyDown(box, { key: 'Enter', keyCode: 13 });
    expect((box as HTMLInputElement).value).toBe('user.');
    fireEvent.click(screen.getByRole('button', { name: 'Search' }));
    await waitFor(() => expect(asked()).toBe('user.'));
  }, 30_000);

  it('names policy changes on the security page', async () => {
    serve({ '/api/audit/search': { items: [row({ action: 'policy.mfa.update' })], sources: [], nextCursor: null } });
    show(<SecurityOverviewPage me={me} />);
    expect(await screen.findByText('Updated the multifactor authentication policy')).toBeTruthy();
  }, 30_000);
});

describe('emailing members of ownerless groups', () => {
  it('asks first, and sends nothing when the answer is no', async () => {
    const policy = { membersToNotify: 2, note: null, weeks: 0, lastNotifiedAt: null, lastGroups: 0, canEdit: true, emailEnabled: true };
    const fetchMock = serve({ '/api/groups/ownerless-policy': policy, 'POST /api/groups/ownerless-policy/notify': { id: 'o1', kind: 'groups.ownerless.notify', state: 'Queued', items: [] } });
    const sent = () => fetchMock.mock.calls.filter(([, init]) => init?.method === 'POST').length;
    show(<OwnerlessPolicyCard />);
    fireEvent.click(await screen.findByRole('button', { name: 'Email members now' }));
    const ask = await screen.findByRole('dialog', { name: 'Email members of ownerless groups now?' });
    expect(within(ask).getByText(/^Up to 2 members of each group/)).toBeTruthy();
    fireEvent.click(within(ask).getByRole('button', { name: 'Cancel' }));
    await act(() => new Promise((r) => setTimeout(r, 50)));
    expect(sent()).toBe(0);
    fireEvent.click(screen.getByRole('button', { name: 'Email members now' }));
    fireEvent.click((await screen.findAllByRole('button', { name: 'Send emails' })).at(-1)!);
    await waitFor(() => expect(sent()).toBe(1));
  }, 30_000);
});

describe('one Vietnamese spelling', () => {
  it('Cancel is written the same in our dialogs and in those of Ant Design', () => {
    expect(antdLocales.vi.Modal?.cancelText).toBe(viTexts.home.cancel);
    expect(antdLocales.vi.Popconfirm?.cancelText).toBe(viTexts.home.cancel);
    expect(JSON.stringify([viTexts, antdLocales.vi])).not.toMatch(/ủy/i);
  });

  it('the idle timeout names the token setting as it is called in the list', () => {
    for (const texts of [en, viTexts]) expect(texts.settings.security.idle.help).toContain(`"${texts.settings.security.tokenPolicy}"`);
  });
});
