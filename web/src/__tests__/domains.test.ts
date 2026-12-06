import { defaultDomainOf, domainOrDefault } from '../lib/domains';

describe('domains', () => {
  const list = [
    { name: 'first.test', isDefault: false },
    { name: 'acme.test', isDefault: true },
  ];

  it('prefers the default domain, else the first one', () => {
    expect(defaultDomainOf(list)).toBe('acme.test');
    expect(defaultDomainOf([{ name: 'only.test', isDefault: false }])).toBe('only.test');
    expect(defaultDomainOf([])).toBeUndefined();
  });

  it('keeps what the admin chose', () => {
    expect(domainOrDefault('first.test', 'acme.test')).toBe('first.test');
  });

  it('uses the default when the field is still empty because the domains came after the form', () => {
    expect(domainOrDefault(undefined, 'acme.test')).toBe('acme.test');
    expect(domainOrDefault('', 'acme.test')).toBe('acme.test');
    expect(domainOrDefault(null, 'acme.test')).toBe('acme.test');
  });

  it('has nothing to submit while no domain is known', () => {
    expect(domainOrDefault(undefined, undefined)).toBeUndefined();
  });
});
