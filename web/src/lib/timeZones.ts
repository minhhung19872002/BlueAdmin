/** Names browsers still list under their old spelling; the current IANA name is what people look for and what is saved. */
const renamed: Record<string, string> = {
  'Asia/Saigon': 'Asia/Ho_Chi_Minh',
  'Asia/Calcutta': 'Asia/Kolkata',
  'Asia/Katmandu': 'Asia/Kathmandu',
  'Asia/Rangoon': 'Asia/Yangon',
  'Europe/Kiev': 'Europe/Kyiv',
  'America/Buenos_Aires': 'America/Argentina/Buenos_Aires',
};

export const currentName = (zone: string) => renamed[zone] ?? zone;

function offsetText(zone: string, at: Date): string {
  const name = new Intl.DateTimeFormat('en-US', { timeZone: zone, timeZoneName: 'longOffset' }).formatToParts(at).find((p) => p.type === 'timeZoneName')?.value ?? 'GMT';
  return name === 'GMT' ? 'GMT+00:00' : name;
}

const minutes = (offset: string) => {
  const m = /GMT([+-])(\d\d):(\d\d)/.exec(offset);
  return m ? (m[1] === '-' ? -1 : 1) * (Number(m[2]) * 60 + Number(m[3])) : 0;
};

/** Every time zone of the browser as "(GMT+07:00) Asia/Ho Chi Minh", west to east; `also` is listed even when the browser does not know it. */
export function timeZoneOptions(also?: string | null, at = new Date()): { value: string; label: string }[] {
  const known = (Intl as unknown as { supportedValuesOf?: (k: string) => string[] }).supportedValuesOf?.('timeZone') ?? [];
  return [...new Set(['UTC', ...known.map(currentName), ...(also ? [also] : [])])]
    .map((value) => {
      try {
        const offset = offsetText(value, at);
        return { value, offset: minutes(offset), label: `(${offset}) ${value.replace(/_/g, ' ')}` };
      } catch {
        return { value, offset: 0, label: value };
      }
    })
    .sort((a, b) => a.offset - b.offset || a.value.localeCompare(b.value))
    .map(({ value, label }) => ({ value, label }));
}
