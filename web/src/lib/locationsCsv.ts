import type { NetworkLocationInput } from '../api/network';

/** One line of a CSV file, with quoted fields ("a, b") and doubled quotes inside them. */
function splitLine(line: string): string[] {
  const out: string[] = [];
  let cur = '';
  let quoted = false;
  for (let i = 0; i < line.length; i++) {
    const c = line[i];
    if (quoted) {
      if (c === '"' && line[i + 1] === '"') {
        cur += '"';
        i++;
      } else if (c === '"') quoted = false;
      else cur += c;
    } else if (c === '"') quoted = true;
    else if (c === ',' || c === '\t') {
      out.push(cur);
      cur = '';
    } else cur += c;
  }
  out.push(cur);
  return out.map((s) => s.trim());
}

const ranges = (v: string | undefined) =>
  (v ?? '')
    .split(/[;\s]+/)
    .map((s) => s.trim())
    .filter(Boolean);

/**
 * Office locations from a CSV or TSV file (docs/11 M-292). Columns by header name: name, city, country, subnets, egress; several ranges in
 * one cell are separated by ";" or spaces. Returns the rows and the line numbers without a name.
 */
export function parseLocationsCsv(text: string): { rows: NetworkLocationInput[]; skipped: number[] } {
  const lines = text.replace(/^﻿/, '').split(/\r?\n/);
  const header = splitLine(lines[0] ?? '').map((h) => h.toLowerCase().replace(/[^a-z]/g, ''));
  const col = (...names: string[]) => header.findIndex((h) => names.includes(h));
  const at = { name: col('name', 'location', 'locationname'), city: col('city'), country: col('country'), subnets: col('subnets', 'subnet'), egress: col('egress', 'egressranges', 'egressip') };
  const rows: NetworkLocationInput[] = [];
  const skipped: number[] = [];
  lines.slice(1).forEach((line, i) => {
    if (!line.trim()) return;
    const cells = splitLine(line);
    const get = (k: number) => (k >= 0 ? cells[k] : undefined);
    const name = get(at.name) ?? '';
    if (!name) {
      skipped.push(i + 2);
      return;
    }
    rows.push({ name, city: get(at.city) || null, country: get(at.country) || null, subnets: ranges(get(at.subnets)), egressRanges: ranges(get(at.egress)) });
  });
  return { rows, skipped };
}

/** Imported rows replace the locations of the same name and add the others. */
export function mergeLocations<T extends NetworkLocationInput>(current: T[], imported: NetworkLocationInput[]): NetworkLocationInput[] {
  const key = (n: string) => n.trim().toLowerCase();
  const byName = new Map(imported.map((r) => [key(r.name), r]));
  const kept = current.map((c) => {
    const r = byName.get(key(c.name));
    if (!r) return c;
    byName.delete(key(c.name));
    return { ...r, id: c.id };
  });
  return [...kept, ...byName.values()];
}
