/**
 * What a reviewed value was at the last approval, when it differs now; undefined when it does not, or when that is not known.
 * An optional value that was empty then and is filled now counts as changed (null).
 */
export function changedFrom<T>(now: T, before: T | null | undefined, optional = false): T | null | undefined {
  if (before === undefined || (before === null && !optional)) return undefined;
  return JSON.stringify(now) === JSON.stringify(before) ? undefined : before;
}
