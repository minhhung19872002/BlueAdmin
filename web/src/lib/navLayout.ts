import type { NavItem } from '../api/me';

/** Top-level order an admin knows from the Microsoft 365 admin center. The server decides what is there; this only places it. */
const order = ['home', 'recommendations', 'users', 'teams', 'roles', 'resources', 'billing.marketplace', 'billing', 'support', 'settings', 'setup', 'reports', 'health'];

/** What the menu shows until "Show all" is chosen. */
const everyday = new Set(['home', 'users', 'teams', 'billing.marketplace', 'billing', 'setup', 'operator']);

const childOrder: Record<string, string[]> = {
  users: ['users.active', 'users.contacts', 'users.guests', 'users.deleted'],
  settings: ['setup.domains', 'settings.services', 'settings.apps', 'settings.crossTenant', 'settings.partners'],
  health: ['health.service', 'health.messages', 'health.feedback', 'health.network', 'health.directorySync'],
};

/** Tabs of the page "Org settings": one entry leads to the three of them. */
const orgSettingsTabs = ['settings.security', 'settings.profile'];

/** Entries that open the admin pages of a product or a workspace; they stand under their own heading. */
export const centerKeys = ['security', 'admincenters'];

/** Entries of the last part of the menu, under the heading "Admin centers". */
export const isCenter = (n: NavItem) => centerKeys.includes(n.key);

const byList = (list: string[]) => (a: NavItem, b: NavItem) => {
  const at = (n: NavItem) => (list.includes(n.key) ? list.indexOf(n.key) : list.length);
  return at(a) - at(b);
};

/** The server's navigation in the places of the Microsoft 365 admin center: Resources and Marketplace on their own, Domains under Settings. */
export function arrangeNav(items: NavItem[]): NavItem[] {
  const take = (parent: string, keys: string[]) => items.find((n) => n.key === parent)?.children.filter((c) => keys.includes(c.key)) ?? [];
  const resources = take('teams', ['groups.resources', 'groups.sites']);
  const market = take('billing', ['billing.marketplace']);
  const domains = take('setup', ['setup.domains']);
  const settings = items.find((n) => n.key === 'settings');
  const moved = new Set([...resources, ...market].map((n) => n.key));
  // Without Settings (a role that only sees domains) Domains stays under Setup.
  if (settings) for (const d of domains) moved.add(d.key);

  const arranged = items.flatMap((n) => {
    if (n.children.length === 0) return [n];
    let children = n.children.filter((c) => !moved.has(c.key));
    if (n.key === 'settings') {
      children = [...domains, ...children];
      if (children.some((c) => c.key === 'settings.services')) children = children.filter((c) => !orgSettingsTabs.includes(c.key));
    }
    if (childOrder[n.key]) children = [...children].sort(byList(childOrder[n.key]));
    return children.length > 0 ? [{ ...n, children }] : [];
  });
  if (resources.length > 0) arranged.push({ key: 'resources', module: 'groups', path: resources[0].path, inSimplifiedView: false, children: resources });
  arranged.push(...market);
  return arranged.sort((a, b) => {
    const at = (n: NavItem) => (order.includes(n.key) ? order.indexOf(n.key) : isCenter(n) ? order.length : order.length + 1);
    return at(a) - at(b);
  });
}

/** The everyday entries and the section of the page on screen; everything when that would hide next to nothing. */
export function everydayNav(items: NavItem[], section?: string): NavItem[] {
  const short = items.filter((n) => everyday.has(n.key) || n.key === section);
  return items.length - short.length > 2 ? short : items;
}

/** The entry the page on screen belongs to; the tabs of Org settings belong to its one entry. */
export function navEntryOf(key: string | undefined, items: NavItem[]): string | undefined {
  if (!key || !orgSettingsTabs.includes(key)) return key;
  const shown = items.some((n) => n.children.some((c) => c.key === 'settings.services'));
  return shown ? 'settings.services' : key;
}
