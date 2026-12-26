/** One step of the offboarding wizard; `requires` and `conflicts` hold keys of other steps, in the same form as `key`. */
export interface SelectableStep {
  key: string;
  requires: readonly string[];
  conflicts: readonly string[];
}

/** The given steps and everything they need, followed to the end. */
function withRequired(steps: readonly SelectableStep[], keys: readonly string[]): Set<string> {
  const all = new Set<string>();
  const queue = [...keys];
  while (queue.length > 0) {
    const key = queue.pop()!;
    if (all.has(key)) continue;
    all.add(key);
    queue.push(...(steps.find((s) => s.key === key)?.requires ?? []));
  }
  return all;
}

/** The given steps and everything that needs one of them. */
function withDependents(steps: readonly SelectableStep[], keys: readonly string[]): Set<string> {
  const all = new Set(keys);
  for (let before = -1; before !== all.size; ) {
    before = all.size;
    for (const s of steps) if (s.requires.some((r) => all.has(r))) all.add(s.key);
  }
  return all;
}

/**
 * The chosen steps after one box is ticked or cleared. Ticking brings what the step requires and clears what conflicts with any of
 * them, declared on either side; whatever goes takes the steps that require it with it, so the choice can always be previewed.
 */
export function toggleStep(steps: readonly SelectableStep[], selected: ReadonlySet<string>, key: string, on: boolean): Set<string> {
  if (!on) {
    const gone = withDependents(steps, [key]);
    return new Set([...selected].filter((k) => !gone.has(k)));
  }
  const added = withRequired(steps, [key]);
  const conflicting = steps
    .filter((s) => !added.has(s.key))
    .filter((s) => s.conflicts.some((c) => added.has(c)) || steps.some((a) => added.has(a.key) && a.conflicts.includes(s.key)))
    .map((s) => s.key);
  const gone = withDependents(steps, conflicting);
  return new Set([...[...selected].filter((k) => !gone.has(k)), ...added]);
}
