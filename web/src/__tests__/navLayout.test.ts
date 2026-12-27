import type { NavItem } from '../api/me';
import { arrangeNav, everydayNav, navEntryOf } from '../lib/navLayout';

const leaf = (key: string): NavItem => ({ key, module: '', path: `/${key}`, inSimplifiedView: true, children: [] });
const group = (key: string, ...children: string[]): NavItem => ({ ...leaf(key), children: children.map(leaf) });
/** The server's tree for a global administrator, in the server's order. */
const tree = [
  leaf('home'), leaf('recommendations'),
  group('users', 'users.active', 'users.guests', 'users.contacts', 'users.deleted'),
  group('teams', 'groups.active', 'groups.sharedMailboxes', 'groups.resources', 'groups.policies', 'groups.sites', 'groups.deleted'),
  group('roles', 'roles.assignments', 'roles.orgUnits'),
  group('billing', 'billing.products', 'billing.marketplace', 'billing.licenses'),
  group('setup', 'setup.guide', 'setup.domains', 'setup.migration'),
  group('settings', 'settings.services', 'settings.security', 'settings.profile', 'settings.apps', 'settings.crossTenant', 'settings.partners'),
  group('health', 'health.service', 'health.directorySync', 'health.messages', 'health.feedback', 'health.network'),
  group('reports', 'reports.usage'), leaf('support'), leaf('security'), leaf('admincenters'), group('operator', 'operator.overview'),
];
const keys = (items: NavItem[]) => items.map((n) => n.key);
const children = (items: NavItem[], key: string) => keys(items.find((n) => n.key === key)!.children);

describe('the menu in the order of the Microsoft 365 admin center', () => {
  it('places every section, with Resources and Marketplace on their own', () => {
    const nav = arrangeNav(tree);
    expect(keys(nav)).toEqual(['home', 'recommendations', 'users', 'teams', 'roles', 'resources', 'billing.marketplace', 'billing', 'support', 'settings', 'setup', 'reports', 'health', 'security', 'admincenters', 'operator']);
    expect(children(nav, 'users')).toEqual(['users.active', 'users.contacts', 'users.guests', 'users.deleted']);
    expect(children(nav, 'resources')).toEqual(['groups.resources', 'groups.sites']);
    expect(children(nav, 'settings')).toEqual(['setup.domains', 'settings.services', 'settings.apps', 'settings.crossTenant', 'settings.partners']);
    expect(children(nav, 'setup')).toEqual(['setup.guide', 'setup.migration']);
    expect(children(nav, 'health')).toEqual(['health.service', 'health.messages', 'health.feedback', 'health.network', 'health.directorySync']);
  });

  it('loses nothing but the two tabs of Org settings, which their entry stands for', () => {
    const flat = (items: NavItem[]): string[] => items.flatMap((n) => (n.children.length > 0 ? flat(n.children) : [n.key]));
    const kept = flat(arrangeNav(tree));
    expect(flat(tree).filter((k) => !kept.includes(k))).toEqual(['settings.security', 'settings.profile']);
    expect(navEntryOf('settings.security', tree)).toBe('settings.services');
    expect(navEntryOf('setup.domains', tree)).toBe('setup.domains');
  });

  it('keeps an entry whose usual section the role does not see', () => {
    const nav = arrangeNav([leaf('home'), group('setup', 'setup.guide', 'setup.domains'), group('teams', 'groups.active'), group('settings', 'settings.profile')].filter((n) => n.key !== 'settings'));
    expect(children(nav, 'setup')).toEqual(['setup.guide', 'setup.domains']);
    expect(keys(nav)).toEqual(['home', 'teams', 'setup']);
    expect(navEntryOf('settings.profile', [group('settings', 'settings.profile')])).toBe('settings.profile');
  });

  it('starts short, with the section of the page on screen', () => {
    const nav = arrangeNav(tree);
    expect(keys(everydayNav(nav))).toEqual(['home', 'users', 'teams', 'billing.marketplace', 'billing', 'setup', 'operator']);
    expect(keys(everydayNav(nav, 'health'))).toContain('health');
    // Nothing worth hiding: all of it.
    const small = nav.filter((n) => ['home', 'users', 'support', 'health'].includes(n.key));
    expect(everydayNav(small)).toBe(small);
  });
});
