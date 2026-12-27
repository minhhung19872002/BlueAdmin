import { act, renderHook } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import type { Tile } from '../api/products';
import { useTiles } from '../modules/settings/useTiles';

const list = (...names: string[]): Tile[] => names.map((name, i) => ({ id: name + i, name, url: 'https://x.example' }));

describe('app tiles while another admin saves theirs', () => {
  const open = (saved: Tile[]) => renderHook(({ s }) => useTiles(s), { initialProps: { s: saved } });

  it('an untouched list shows the newer one', () => {
    const h = open(list('Wiki'));
    h.rerender({ s: list('Wiki', 'Payroll') });
    expect(h.result.current.tiles.map((x) => x.name)).toEqual(['Wiki', 'Payroll']);
    expect(h.result.current.changed).toBe(false);
  });

  it('what is typed stays and the page says so, until it is dropped', () => {
    const h = open(list('Wiki'));
    act(() => h.result.current.change(list('Wiki', 'Mine')));
    h.rerender({ s: list('Wiki', 'Theirs') });
    expect(h.result.current.tiles.map((x) => x.name)).toEqual(['Wiki', 'Mine']);
    expect(h.result.current.changed).toBe(true);
    act(() => h.result.current.reset(list('Wiki', 'Theirs')));
    expect(h.result.current.tiles.map((x) => x.name)).toEqual(['Wiki', 'Theirs']);
    expect(h.result.current.changed).toBe(false);
  });

  it('its own save is not the change of someone else, also when typing went on', () => {
    const h = open(list('Wiki'));
    act(() => h.result.current.change(list('Wiki', ' Mine ')));
    act(() => h.result.current.sending(h.result.current.tiles));
    act(() => h.result.current.change(list('Wiki', 'Mine', 'More')));
    h.rerender({ s: list('Wiki', 'Mine') });
    expect(h.result.current.tiles).toHaveLength(3);
    expect(h.result.current.changed).toBe(false);
  });
});
