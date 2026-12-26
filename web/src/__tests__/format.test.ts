import { formatBytes, formatDate, formatDateTime } from '../lib/format';

describe('format', () => {
  it('uses the admin time zone', () => {
    const v = '2026-01-01T23:30:00Z';
    expect(formatDateTime(v, 'en', 'Asia/Ho_Chi_Minh')).toContain('2026');
    expect(formatDateTime(v, 'en', 'Asia/Ho_Chi_Minh')).not.toEqual(formatDateTime(v, 'en', 'UTC'));
  });

  it('falls back to UTC on an unknown zone', () => {
    expect(formatDateTime('2026-01-01T00:00:00Z', 'en', 'Not/AZone')).toContain('2026');
  });

  it('formats bytes per locale', () => {
    expect(formatBytes(1536, 'en')).toBe('1.5 KB');
    expect(formatBytes(1536, 'vi')).toBe('1,5 KB');
  });

  it('keeps a calendar date on its day in every zone', () => {
    expect(formatDate('2026-12-26', 'en', 'America/New_York')).toBe('Dec 26, 2026');
    expect(formatDate('2026-12-26', 'en', 'Asia/Ho_Chi_Minh')).toBe('Dec 26, 2026');
    expect(formatDate('2026-12-26T02:00:00Z', 'en', 'America/New_York')).toBe('Dec 25, 2026');
  });
});
