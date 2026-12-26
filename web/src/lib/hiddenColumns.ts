const strings = (v: unknown): string[] => (Array.isArray(v) ? v.filter((x): x is string => typeof x === 'string') : []);

function read(key: string): unknown {
  try {
    return JSON.parse(localStorage.getItem(key) ?? 'null') as unknown;
  } catch {
    return null;
  }
}

/** Column names kept in this browser; a damaged entry reads as none. */
export const readHidden = (key: string): string[] => strings(read(key));

/** The same per report. */
export function readHiddenByReport(key: string): Record<string, string[]> {
  const saved = read(key);
  if (!saved || typeof saved !== 'object' || Array.isArray(saved)) return {};
  return Object.fromEntries(Object.entries(saved).map(([k, v]) => [k, strings(v)]));
}

/** Keeps a choice in this browser; where storage is full or blocked it lasts for the visit. */
export function keep(key: string, value: unknown): void {
  try {
    localStorage.setItem(key, JSON.stringify(value));
  } catch {
    // Nothing to tell: the choice still applies on screen.
  }
}
