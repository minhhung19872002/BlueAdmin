/** `YYYY-MM-DDTHH:mm` (a datetime-local field) for a moment, read on a clock in the time zone. */
export function toZonedInput(value: string | null | undefined, timeZone: string): string {
  const d = value ? new Date(value) : null;
  if (!d || Number.isNaN(d.getTime())) return '';
  return new Date(d.getTime() + offsetOf(d, timeZone)).toISOString().slice(0, 16);
}

/** The moment a datetime-local value names in the time zone, as ISO text; null when it is empty or not a date. */
export function fromZonedInput(value: string, timeZone: string): string | null {
  const wall = value ? Date.parse(`${value.slice(0, 16)}:00Z`) : NaN;
  if (Number.isNaN(wall)) return null;
  // The offset depends on the moment itself: a second look settles it around a clock change.
  const first = wall - offsetOf(new Date(wall), timeZone);
  return new Date(wall - offsetOf(new Date(first), timeZone)).toISOString();
}

/** Milliseconds a clock in the zone is ahead of UTC at a moment. */
function offsetOf(at: Date, timeZone: string): number {
  let parts: Intl.DateTimeFormatPart[];
  try {
    parts = new Intl.DateTimeFormat('en-US', { timeZone, hourCycle: 'h23', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit' }).formatToParts(at);
  } catch {
    return 0; // An unknown zone reads as UTC, like formatDateTime.
  }
  const n = (type: string) => Number(parts.find((p) => p.type === type)?.value);
  return Date.UTC(n('year'), n('month') - 1, n('day'), n('hour'), n('minute'), n('second')) - Math.floor(at.getTime() / 1000) * 1000;
}
