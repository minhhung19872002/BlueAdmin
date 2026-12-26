import { QueryClient, QueryObserver } from '@tanstack/react-query';
import i18n, { applyLocale } from '../i18n';
import vi_ from '../i18n/vi.json';
import { antdLocales } from '../lib/antdLocale';
import { forgetOtherLanguage } from '../lib/otherLanguage';
import { nameParts } from '../lib/partNames';

describe('language', () => {
  it('asks again for what is on screen and drops the rest, but keeps the admin', async () => {
    const client = new QueryClient();
    const read = vi.fn().mockResolvedValue('text');
    const stop = new QueryObserver(client, { queryKey: ['posts'], queryFn: read, staleTime: 60_000 }).subscribe(() => undefined);
    await vi.waitFor(() => expect(client.getQueryData(['posts'])).toBe('text'));
    client.setQueryData(['health'], 'old');
    client.setQueryData(['me'], 'me');
    forgetOtherLanguage(client);
    await vi.waitFor(() => expect(read).toHaveBeenCalledTimes(2));
    expect(client.getQueryData(['health'])).toBeUndefined();
    expect(client.getQueryData(['me'])).toBe('me');
    stop();
  });

  it('remembers the language for the pages without an admin', async () => {
    await applyLocale('vi');
    expect([i18n.language, document.documentElement.lang, localStorage.getItem('ba-locale')]).toEqual(['vi', 'vi', 'vi']);
    await applyLocale('en');
    expect(localStorage.getItem('ba-locale')).toBe('en');
  });

  it('writes each Vietnamese word one way (xoá, not xóa)', () => {
    const tones = /[\u0300\u0301\u0303\u0309\u0323]/g;
    const spellings = new Map<string, Set<string>>();
    for (const word of JSON.stringify([vi_, antdLocales.vi]).toLowerCase().match(/\p{L}+/gu) ?? []) {
      const parts = word.normalize('NFD');
      const key = parts.replace(tones, '') + (parts.match(tones) ?? []).join('');
      spellings.set(key, (spellings.get(key) ?? new Set()).add(word));
    }
    expect([...spellings.values()].filter((s) => s.size > 1).map((s) => [...s].join(' / '))).toEqual([]);
  });

  it("completes Ant Design's Vietnamese", () => {
    expect(JSON.stringify([antdLocales.vi.global, antdLocales.vi.DatePicker])).not.toMatch(/Select an? (hour|minute|second|meridiem)"|"Clear"/);
    expect(antdLocales.vi.global?.clear).toBe('Xoá');
  });

  it('names the parts of Ant Design in the language on screen, and again when it changes', async () => {
    document.body.innerHTML =
      '<button id="add"><span role="img" aria-label="user-add" class="anticon anticon-user-add"></span>Add</button>' +
      '<button id="find"><span role="img" aria-label="search" class="anticon anticon-search"></span></button>' +
      '<span id="own" role="img" aria-label="Allowed" class="anticon anticon-check"></span>' +
      '<span id="up" role="button" aria-label="Increase Value"></span>' +
      '<ul class="ant-rate"><li><div id="star" role="radio" aria-posinset="2" aria-setsize="5"><span role="img" aria-label="star" class="anticon anticon-star"></span></div></li></ul>';
    const label = (q: string) => document.querySelector(q)!.getAttribute('aria-label');
    await applyLocale('vi');
    nameParts(document.body, i18n.t);
    expect([label('#add span'), label('#find span'), label('#own'), label('#up'), label('#star')]).toEqual([null, 'Tìm', 'Allowed', 'Tăng', '2 trên 5 sao']);
    expect(document.querySelector('#add span')!.getAttribute('aria-hidden')).toBe('true');
    // A search that waits shows another icon in the same button.
    document.querySelector('#find')!.innerHTML = '<span role="img" aria-label="loading" class="anticon anticon-loading"></span>';
    nameParts(document.body, i18n.t);
    expect(label('#find span')).toBe('Đang tải');
    document.querySelector('#find')!.innerHTML = '<span role="img" aria-label="search" class="anticon anticon-search"></span>';
    await applyLocale('en');
    nameParts(document.body, i18n.t);
    expect([label('#find span'), label('#up'), label('#star')]).toEqual(['Search', 'Increase', '2 of 5 stars']);
  });
});
