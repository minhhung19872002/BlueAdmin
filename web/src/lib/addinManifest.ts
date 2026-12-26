/** Characters of a manifest (docs/05-hop-dong-quan-tri.md 5.6). */
export const MAX_MANIFEST = 65_536;

/** A chosen manifest file as JSON; what is in it is checked by BlueOffice. Rejects with the code of what is wrong. */
export async function readManifest(file: Pick<Blob, 'text'>): Promise<Record<string, unknown>> {
  let text: string;
  try {
    text = await file.text();
  } catch {
    throw { code: 'file_unreadable' };
  }
  if (text.length > MAX_MANIFEST) throw { code: 'manifest_too_large' };
  let value: unknown;
  try {
    value = JSON.parse(text.replace(/^\uFEFF/, ''));
  } catch {
    throw { code: 'manifest_invalid' };
  }
  if (typeof value !== 'object' || value === null || Array.isArray(value)) throw { code: 'manifest_invalid' };
  return value as Record<string, unknown>;
}
