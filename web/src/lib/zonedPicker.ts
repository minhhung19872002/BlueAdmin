import dayjs, { type Dayjs } from 'dayjs';
import { fromZonedInput, toZonedInput } from './zonedInput';

// Ant Design's date pickers only know the browser's clock. Their value here is the clock on the admin's own wall (to the minute),
// turned into a moment again when it is sent.

export const toWall = (value: string | Date, timeZone: string): Dayjs => dayjs(toZonedInput(typeof value === 'string' ? value : value.toISOString(), timeZone));

export const fromWall = (wall: Dayjs, timeZone: string): string => fromZonedInput(wall.format('YYYY-MM-DDTHH:mm'), timeZone)!;

const DAY = 86_400_000;

/** From the first moment of the first minute to the last moment of the last one, never stretched past the longest range the server takes. */
export function wallRange(from: Dayjs, to: Dayjs, timeZone: string, maxDays: number): { from: string; to: string } {
  const start = fromWall(from, timeZone);
  const end = Date.parse(fromWall(to, timeZone));
  const limit = Date.parse(start) + maxDays * DAY;
  return { from: start, to: new Date(end > limit ? end : Math.min(end + 59_999, limit)).toISOString() };
}
