/**
 * What was typed in a form when saving it needs a fresh sign-in: kept in this tab for the trip to BlueID and back, for ten minutes.
 * Whoever calls it leaves out passwords, keys and tokens; `retype` says one was typed and has to be typed again.
 */
export interface KeptForm<T> {
  values: T;
  retype: boolean;
}

const PREFIX = 'ba-kept-form:';
const MAX_AGE = 10 * 60_000;

const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v);

/** `owner`: the admin who typed it. Someone else may be the one who signs in. */
export function keepForm(name: string, owner: string, values: object, retype = false, now = Date.now()): void {
  try {
    sessionStorage.setItem(PREFIX + name, JSON.stringify({ at: now, owner, retype, values }));
  } catch {
    // No storage: the admin types it again.
  }
}

export function readKeptForm<T extends object>(name: string, owner: string, now = Date.now()): KeptForm<T> | undefined {
  try {
    const v = JSON.parse(sessionStorage.getItem(PREFIX + name) ?? 'null') as unknown;
    if (!isRecord(v) || v.owner !== owner || typeof v.at !== 'number' || now - v.at > MAX_AGE || !isRecord(v.values)) return undefined;
    return { values: v.values as T, retype: v.retype === true };
  } catch {
    return undefined;
  }
}

export function dropKeptForm(name: string): void {
  try {
    sessionStorage.removeItem(PREFIX + name);
  } catch {
    // Nothing was kept.
  }
}

/** A product's field that may hold a secret, by its name: its text is never kept. */
export const looksSecret = (key: string): boolean => /passw|passphrase|secret|token|credential|(api|private|access|signing|encryption)[._]?key/i.test(key);
