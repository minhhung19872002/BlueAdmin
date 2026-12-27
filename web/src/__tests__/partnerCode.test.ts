import { beforeEach, describe, expect, it } from 'vitest';
import { codeOf, dropPartnerCode, keptPartnerCode, takePartnerCode } from '../lib/partnerCode';

describe('the code of a partner invitation', () => {
  beforeEach(() => sessionStorage.clear());

  it('leaves the address and stays in the tab until it is dropped', () => {
    window.history.replaceState(null, '', '/settings/partners/accept#' + encodeURIComponent('a+b/c='));
    takePartnerCode();
    expect(window.location.hash).toBe('');
    expect(window.location.pathname).toBe('/settings/partners/accept');
    expect(keptPartnerCode()).toBe('a+b/c=');
    dropPartnerCode();
    expect(keptPartnerCode()).toBe('');
  });

  it('is taken on its own page only, and never from a broken escape', () => {
    window.history.replaceState(null, '', '/users#abc');
    takePartnerCode();
    expect(window.location.hash).toBe('#abc');
    window.history.replaceState(null, '', '/settings/partners/accept#%E0%A4%A');
    takePartnerCode();
    expect(keptPartnerCode()).toBe('');
  });

  it('is read from a pasted link or alone', () => {
    expect(codeOf('  https://admin.example/settings/partners/accept#a%2Bb ')).toBe('a+b');
    expect(codeOf('a+b')).toBe('a+b');
    expect(codeOf('x#%E0%A4%A')).toBe('%E0%A4%A');
  });
});
