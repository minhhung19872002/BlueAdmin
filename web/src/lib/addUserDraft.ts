/**
 * What was typed in "Add a user" when giving an admin role needs a fresh sign-in: kept in this tab for the trip to BlueID and back.
 * A typed password is never kept; the wizard then starts again at the first step.
 */
export interface AddUserDraft {
  basics: { givenName?: string; familyName?: string; displayName: string; userNameLocalPart: string; domain: string; passwordMode: 'auto' | 'manual'; forceChange: boolean };
  licenses: string[];
  /** Apps turned off, by license. */
  plansOff?: Record<string, string[]>;
  profile: Record<string, string | undefined>;
  roles: string[];
}

const KEY = 'ba-add-user-draft';
const MAX_AGE = 10 * 60_000;

export function keepDraft(d: AddUserDraft, now = Date.now()): void {
  const { givenName, familyName, displayName, userNameLocalPart, domain, passwordMode, forceChange } = d.basics;
  try {
    // Named one by one: the form's values also hold the typed password.
    sessionStorage.setItem(KEY, JSON.stringify({ at: now, draft: { ...d, basics: { givenName, familyName, displayName, userNameLocalPart, domain, passwordMode, forceChange } } }));
  } catch {
    // No storage: the admin types it again.
  }
}

/** Reads the draft; it is used once. */
export function readDraft(now = Date.now()): AddUserDraft | undefined {
  try {
    const raw = sessionStorage.getItem(KEY);
    if (!raw) return undefined;
    const v = JSON.parse(raw) as { at: number; draft: AddUserDraft };
    return now - v.at <= MAX_AGE ? v.draft : undefined;
  } catch {
    return undefined;
  }
}

export function dropDraft(): void {
  try {
    sessionStorage.removeItem(KEY);
  } catch {
    // Nothing was kept.
  }
}
