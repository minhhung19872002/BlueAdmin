import { beforeEach, describe, expect, it, vi } from 'vitest';
import { dropDraft, keepDraft, readDraft, type AddUserDraft } from '../lib/addUserDraft';

const draft: AddUserDraft = {
  basics: { displayName: 'An', userNameLocalPart: 'an', domain: 'acme.test', passwordMode: 'manual', forceChange: true },
  licenses: ['mail.standard'],
  profile: { jobTitle: 'Lead' },
  roles: ['USER_ADMIN'],
};

describe('add-user draft', () => {
  const store = new Map<string, string>();
  beforeEach(() => {
    store.clear();
    vi.stubGlobal('sessionStorage', { getItem: (k: string) => store.get(k) ?? null, setItem: (k: string, v: string) => store.set(k, v), removeItem: (k: string) => store.delete(k) });
  });

  it('comes back after the sign-in, without the typed password', () => {
    keepDraft({ ...draft, basics: { ...draft.basics, password: 'Secret-123' } as AddUserDraft['basics'] }, 1000);
    expect([...store.values()].join()).not.toContain('Secret-123');
    expect(readDraft(2000)).toEqual(draft);
    dropDraft();
    expect(readDraft(2000)).toBeUndefined();
  });

  it('is not used after ten minutes', () => {
    keepDraft(draft, 0);
    expect(readDraft(10 * 60_000 + 1)).toBeUndefined();
  });
});
