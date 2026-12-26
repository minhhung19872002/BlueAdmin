/** What an admin should see of a manifest before it is deployed. BlueOffice checks the file itself. */
export interface ManifestSummary {
  id: string;
  name: string;
  version: string;
  permissions: string[];
  allowedOrigins: string[];
}

const strings = (v: unknown): string[] => (Array.isArray(v) ? v.filter((x): x is string => typeof x === 'string') : []);

/** Null when the text is not a JSON object with an id: not an add-in manifest. */
export function readManifest(text: string, locale: string): ManifestSummary | null {
  let m: Record<string, unknown>;
  try {
    const parsed: unknown = JSON.parse(text);
    if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) return null;
    m = parsed as Record<string, unknown>;
  } catch {
    return null;
  }
  if (typeof m.id !== 'string' || !m.id) return null;
  const names = (typeof m.name === 'object' && m.name !== null ? m.name : { en: m.name }) as Record<string, unknown>;
  const name = names[locale.slice(0, 2)] ?? names.en;
  return {
    id: m.id,
    name: typeof name === 'string' && name ? name : m.id,
    version: typeof m.version === 'string' ? m.version : '',
    permissions: strings(m.permissions),
    allowedOrigins: strings(m.allowedOrigins),
  };
}
