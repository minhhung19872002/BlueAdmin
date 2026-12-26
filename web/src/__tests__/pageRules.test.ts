import { recordValue, withService } from '../lib/dnsRecord';
import { mixesScripts } from '../lib/scripts';
import { savedColumns } from '../lib/savedColumns';

describe('saved columns', () => {
  const known = ['office', 'department'] as const;
  afterEach(() => localStorage.clear());

  it('ignores columns that no longer exist and damaged entries', () => {
    localStorage.setItem('c', '["department","gone"]');
    expect(savedColumns('c', known, ['office'])).toEqual(['department']);
    localStorage.setItem('c', '[]');
    expect(savedColumns('c', known, ['office'])).toEqual([]);
    for (const bad of ['{', '{"a":1}', 'null']) {
      localStorage.setItem('c', bad);
      expect(savedColumns('c', known, ['office'])).toEqual(['office']);
    }
  });
});

describe('DNS records of a domain', () => {
  it('copies exactly what the DNS provider needs', () => {
    expect(recordValue({ value: 'v=spf1 -all', priority: null })).toBe('v=spf1 -all');
    expect(recordValue({ value: 'mail.example.test', priority: 0 })).toBe('0 mail.example.test');
    expect(recordValue({ value: 'sip.example.test', priority: 1, weight: 5, port: 443 })).toBe('1 5 443 sip.example.test');
  });

  it('turning email off keeps the other services', () => {
    expect(withService(['email', 'chat'], 'email', false)).toEqual(['chat']);
    expect(withService(['chat'], 'email', true)).toEqual(['chat', 'email']);
    expect(withService(null, 'email', true)).toEqual(['email']);
  });
});

describe('domain names in two alphabets', () => {
  it('asks only when one label mixes them', () => {
    expect(['contoso.vn', 'ví-dụ.vn', 'пример.com', 'shop-24.example', ''].some(mixesScripts)).toBe(false);
    expect(['\u0430pple.com', 'www.g\u03bfogle.test'].every(mixesScripts)).toBe(true);
  });
});
