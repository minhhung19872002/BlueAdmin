import type { Group, GroupChanges, GroupPolicy } from '../api/groups';

/** The part of a group's address before the @, as the server checks it: no dot at either end. */
export const validGroupMailName = (v: string): boolean => /^[A-Za-z0-9_-](?:[A-Za-z0-9._-]{0,62}[A-Za-z0-9_-])?$/.test(v);

/** The part of an account's address before the @, as the server checks it: a letter or digit at both ends, no two dots in a row. */
export const validAccountName = (v: string): boolean => /^[A-Za-z0-9](?:[A-Za-z0-9._%+'-]{0,62}[A-Za-z0-9])?$/.test(v) && !v.includes('..');

/** What the edit form shows for a group. */
export function groupFormValues(g: Group): GroupChanges {
  const at = g.mail?.lastIndexOf('@') ?? -1;
  return {
    displayName: g.displayName,
    description: g.description ?? '',
    visibility: g.visibility ?? 'PUBLIC',
    dynamicRule: g.dynamicRule ?? '',
    ...(g.type === 'COLLABORATION' ? { allowGuests: !!g.allowGuests } : {}),
    ...(g.mail ? { mailLocalPart: g.mail.slice(0, at), domain: g.mail.slice(at + 1) } : {}),
  };
}

/**
 * Only what the admin changed since the form opened, so a change someone else made meanwhile to another field stays. The two
 * halves of the address go together.
 */
export function groupChanges(opened: GroupChanges, now: GroupChanges): GroupChanges {
  const changes: GroupChanges = {};
  for (const k of ['displayName', 'description', 'visibility', 'dynamicRule'] as const) {
    if (now[k] !== undefined && now[k].trim() !== (opened[k] ?? '')) changes[k] = now[k].trim();
  }
  if (now.allowGuests !== undefined && now.allowGuests !== opened.allowGuests) changes.allowGuests = now.allowGuests;
  if ((now.mailLocalPart ?? '') !== (opened.mailLocalPart ?? '') || (now.mailLocalPart && now.domain !== opened.domain)) {
    changes.mailLocalPart = now.mailLocalPart;
    changes.domain = now.domain;
  }
  return changes;
}

export interface GroupPolicyValues {
  prefix: string;
  suffix: string;
  blockedWords: string[];
  enabled: boolean;
  days: number;
  appliesTo: 'ALL' | 'GROUPS';
  groupIds: string[];
}

/**
 * The whole policy to save. With expiry off its other fields are not on the page, so the form does not give them: the saved
 * ones are kept, because the server refuses a policy without them.
 */
export function groupPolicyBody(v: GroupPolicyValues, saved: GroupPolicy): GroupPolicy {
  const e = v.enabled ? v : saved.expiration;
  return {
    naming: { prefix: v.prefix, suffix: v.suffix, blockedWords: v.blockedWords },
    expiration: { enabled: v.enabled, days: e.days, appliesTo: e.appliesTo, groupIds: e.appliesTo === 'GROUPS' ? (e.groupIds ?? []) : [] },
  };
}

const GB = 1024 * 1024 * 1024;

/** A site's storage limit in GB as the form shows it (one decimal). */
export const quotaInGb = (bytes: number | null): number | null => (bytes ? Math.round((bytes / GB) * 10) / 10 : null);

/** The new limit in bytes, or undefined when the admin left the shown number alone (it is rounded: sending it back would change the limit). */
export function quotaChange(gb: number | null | undefined, savedBytes: number | null): number | undefined {
  if (!gb || gb === quotaInGb(savedBytes)) return undefined;
  const bytes = Math.round(gb * GB);
  return bytes === savedBytes ? undefined : bytes;
}
