/** The columns someone chose earlier in this browser. Names a newer version no longer has, or a damaged entry, never break the page. */
export function savedColumns<T extends string>(key: string, known: readonly T[], fallback: T[]): T[] {
  try {
    const saved = JSON.parse(localStorage.getItem(key) ?? 'null') as unknown;
    return Array.isArray(saved) ? known.filter((c) => saved.includes(c)) : fallback;
  } catch {
    return fallback;
  }
}
