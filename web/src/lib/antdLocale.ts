import enUS from 'antd/es/locale/en_US';
import viVN from 'antd/es/locale/vi_VN';
import type { Locale } from '../i18n';

/** Ant Design writes "ủy" where this app writes "uỷ": one spelling on screen. */
function respell<T>(value: T): T {
  if (typeof value === 'string') return value.replaceAll('ủy', 'uỷ') as T;
  if (value === null || typeof value !== 'object' || Array.isArray(value)) return value;
  return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, respell(v)])) as T;
}

/** The texts of Ant Design's own parts (OK, Cancel, empty tables), by language. */
export const antdLocales: Record<Locale, typeof enUS> = { en: enUS, vi: respell(viVN) };
