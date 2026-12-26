/** How the DNS summary looks: green only when something was checked, all of it is right and every product answered. */
export function dnsSummaryType(d: { ok: number; missing: number; mismatch: number; unknown: number; sources: readonly { records: { ok: boolean } }[] }): 'success' | 'warning' | 'info' {
  if (d.missing + d.mismatch > 0) return 'warning';
  return d.ok > 0 && d.unknown === 0 && d.sources.every((s) => s.records.ok) ? 'success' : 'info';
}
