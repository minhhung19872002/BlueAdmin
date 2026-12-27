import { useEffect, useRef, useState } from 'react';
import type { Tile } from '../../api/products';

/** The tiles as people see them: the server trims what is typed and gives each tile a new id. */
const content = (tiles: Tile[]) => JSON.stringify(tiles.map((x) => [x.name, x.url, x.description, x.iconUrl].map((v) => (v ?? '').trim())));

export const sameTiles = (a: Tile[], b: Tile[]) => content(a) === content(b);

/**
 * The tiles being edited while newer saved ones may arrive: an untouched list shows them; what was typed stays, and `changed` says that
 * the saved list is no longer the one it started from. `sending` is what this page saves itself, which is nobody else's change.
 */
export function useTiles(saved: Tile[] | undefined) {
  const [tiles, setTiles] = useState<Tile[]>(saved ?? []);
  const [changed, setChanged] = useState(false);
  const typed = useRef(tiles);
  const base = useRef(saved);
  const sent = useRef<Tile[] | null>(null);
  const change = (next: Tile[]) => {
    typed.current = next;
    setTiles(next);
  };
  const reset = (to: Tile[]) => {
    change(to);
    setChanged(false);
  };
  useEffect(() => {
    if (!saved || saved === base.current) return;
    const before = base.current ?? [];
    base.current = saved;
    const own = sent.current !== null && sameTiles(sent.current, saved);
    if (own) setChanged(false);
    if (sameTiles(typed.current, before) || sameTiles(typed.current, saved)) {
      typed.current = saved;
      setTiles(saved);
      setChanged(false);
    } else if (!own && !sameTiles(before, saved)) setChanged(true);
  }, [saved]);
  return { tiles, changed, change, reset, sending: (next: Tile[] | null) => void (sent.current = next) };
}
