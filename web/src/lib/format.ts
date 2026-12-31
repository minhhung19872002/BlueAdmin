// Dates and numbers in the admin's own locale and time zone (spec 0.8).

export function formatDateTime(value: string | Date | null | undefined, locale: string, timeZone: string): string {
  if (!value) return '';
  const d = typeof value === 'string' ? new Date(value) : value;
  if (Number.isNaN(d.getTime())) return '';
  try {
    return new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeStyle: 'short', timeZone }).format(d);
  } catch {
    return new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeStyle: 'short', timeZone: 'UTC' }).format(d);
  }
}

export function formatDate(value: string | Date | null | undefined, locale: string, timeZone: string): string {
  if (!value) return '';
  // A calendar date without a time is that day everywhere: no zone may move it to the day before.
  if (typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value)) timeZone = 'UTC';
  const d = typeof value === 'string' ? new Date(value) : value;
  if (Number.isNaN(d.getTime())) return '';
  try {
    return new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeZone }).format(d);
  } catch {
    return new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeZone: 'UTC' }).format(d);
  }
}

export function formatNumber(value: number, locale: string): string {
  return new Intl.NumberFormat(locale).format(value);
}

const units = ['B', 'KB', 'MB', 'GB', 'TB'] as const;

export function formatBytes(value: number, locale: string): string {
  let v = value;
  let i = 0;
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024;
    i++;
  }
  return `${new Intl.NumberFormat(locale, { maximumFractionDigits: i === 0 ? 0 : 1 }).format(v)} ${units[i]}`;
}

/** An amount in the currency's smallest unit (as payment providers give it), e.g. 1100000 VND or 1999 USD cents. */
/** Decimal places of a currency's smallest unit (VND 0, USD 2). */
export const currencyDigits = (currency: string): number =>
  new Intl.NumberFormat('en', { style: 'currency', currency }).resolvedOptions().maximumFractionDigits ?? 0;

export function formatMoney(minor: number, currency: string, locale: string): string {
  const f = new Intl.NumberFormat(locale, { style: 'currency', currency });
  const digits = f.resolvedOptions().maximumFractionDigits ?? 0;
  return f.format(minor / 10 ** digits);
}
