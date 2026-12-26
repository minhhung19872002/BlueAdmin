import dayjs from 'dayjs';
import { dayRange } from '../lib/dayRange';
import { timeZoneOptions } from '../lib/timeZones';
import { fromZonedInput, toZonedInput } from '../lib/zonedInput';

describe('times typed and shown in a chosen zone', () => {
  it('reads and writes a date and time field on the clock of the zone', () => {
    expect(toZonedInput('2026-12-26T18:30:00Z', 'Asia/Ho_Chi_Minh')).toBe('2026-12-27T01:30');
    expect(fromZonedInput('2026-12-27T01:30', 'Asia/Ho_Chi_Minh')).toBe('2026-12-26T18:30:00.000Z');
    expect(toZonedInput(null, 'UTC')).toBe('');
    expect(fromZonedInput('', 'UTC')).toBeNull();
    expect(fromZonedInput('2026-01-01T00:00', 'Not/AZone')).toBe('2026-01-01T00:00:00.000Z');
  });

  it('is right on both sides of a clock change', () => {
    for (const v of ['2026-03-08T01:30', '2026-03-08T03:30', '2026-10-31T23:59', '2026-11-01T04:00'])
      expect(toZonedInput(fromZonedInput(v, 'America/New_York'), 'America/New_York')).toBe(v);
  });

  it('a date filter covers whole days', () => {
    const day = dayjs('2026-12-26T10:15:00');
    const { from, to } = dayRange(day, day);
    expect(from).toBe(new Date(2026, 11, 26, 0, 0, 0, 0).toISOString());
    expect(to).toBe(new Date(2026, 11, 26, 23, 59, 59, 999).toISOString());
    expect(dayRange(null, null)).toEqual({ from: null, to: null });
  });

  it('lists zones by offset under their current names', () => {
    const zones = timeZoneOptions('Asia/Ho_Chi_Minh', new Date('2026-12-26T00:00:00Z'));
    expect(zones.find((z) => z.value === 'Asia/Ho_Chi_Minh')?.label).toBe('(GMT+07:00) Asia/Ho Chi Minh');
    expect(zones.some((z) => z.value === 'Asia/Saigon')).toBe(false);
    expect(new Set(zones.map((z) => z.value)).size).toBe(zones.length);
    expect(zones.findIndex((z) => z.value === 'America/New_York')).toBeLessThan(zones.findIndex((z) => z.value === 'UTC'));
  });
});
