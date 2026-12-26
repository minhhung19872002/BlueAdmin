import type { Dayjs } from 'dayjs';
import { toZonedInput } from './zonedInput';
import { fromWall, toWall } from './zonedPicker';

// Days picked in a date picker, read on the admin's own clock (zonedPicker): from the first moment of a day or to its last one.
// A value nobody changed is sent exactly as it was.

const DAY = 'YYYY-MM-DD';
const MINUTE = 'YYYY-MM-DDTHH:mm';

/** What a picker shows for a moment, if there is one. A date without a time is that day everywhere, as formatDate reads it. */
export function toPicker(value: string | null | undefined, timeZone: string): Dayjs | undefined {
  if (!value || Number.isNaN(Date.parse(value))) return undefined;
  return toWall(value, /^\d{4}-\d{2}-\d{2}$/.test(value) ? 'UTC' : timeZone);
}

/** The moment a day and time picker names. */
export function pickedMoment(picked: Dayjs | null | undefined, timeZone: string, was?: string | null): string | null {
  if (!picked) return null;
  return same(picked, timeZone, was, MINUTE) ? was! : fromWall(picked, timeZone);
}

/** The first moment of the picked day. */
export function pickedDayStart(picked: Dayjs | null | undefined, timeZone: string, was?: string | null): string | null {
  if (!picked) return null;
  return same(picked, timeZone, was, DAY) ? was! : fromWall(picked.startOf('day'), timeZone);
}

/** The last moment of the picked day. */
export function pickedDayEnd(picked: Dayjs | null | undefined, timeZone: string, was?: string | null): string | null {
  if (!picked) return null;
  if (same(picked, timeZone, was, DAY)) return was!;
  return new Date(Date.parse(fromWall(picked.add(1, 'day').startOf('day'), timeZone)) - 1).toISOString();
}

/** Whether a picker's day is after today on a clock in the zone. */
export const isAfterToday = (picked: Dayjs, timeZone: string, now = new Date()): boolean => picked.format(DAY) > toZonedInput(now.toISOString(), timeZone).slice(0, 10);

const same = (picked: Dayjs, timeZone: string, was: string | null | undefined, unit: string): boolean => toPicker(was, timeZone)?.format(unit) === picked.format(unit);
