/** One setting the org settings search can find, and the page it lives on. */
export interface SettingEntry {
  label: string;
  section: string;
  path: string;
}

/** Lower case without Vietnamese (or other) diacritics, so "mat khau" finds "Mật khẩu". */
export function fold(text: string): string {
  return text
    .normalize("NFD")
    .replace(/\p{M}/gu, "")
    .replace(/đ/g, "d")
    .replace(/Đ/g, "D")
    .toLowerCase();
}

/**
 * Settings whose name or page holds every word of the query, in any order (like "Search all settings" in the
 * admin center). Matches on the name come before matches on the page only.
 */
export function searchSettings(
  entries: SettingEntry[],
  query: string,
): SettingEntry[] {
  const words = fold(query).split(/\s+/).filter(Boolean);
  if (words.length === 0) return [];
  const hits = entries.filter((e) => {
    const text = fold(`${e.label} ${e.section}`);
    return words.every((w) => text.includes(w));
  });
  const onLabel = (e: SettingEntry) =>
    words.every((w) => fold(e.label).includes(w));
  return [...hits.filter(onLabel), ...hits.filter((e) => !onLabel(e))];
}
