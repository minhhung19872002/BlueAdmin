import enUS from 'antd/es/locale/en_US';
import viVN from 'antd/es/locale/vi_VN';
import type { Locale } from '../i18n';
import texts from '../i18n/vi.json';

const spellings = 'òa oà óa oá ỏa oả õa oã ọa oạ òe oè óe oé ỏe oẻ õe oẽ ọe oẹ ùy uỳ úy uý ủy uỷ ũy uỹ ụy uỵ'.split(' ');

/** Ant Design writes "ủy", "xóa" where this app writes "uỷ", "xoá": one spelling on screen. */
function respell<T>(value: T): T {
  if (typeof value === 'string') return value.replace(/[òóỏõọ][ae]|[ùúủũụ]y/g, (s) => spellings[spellings.indexOf(s) + 1] ?? s) as T;
  if (value === null || typeof value !== 'object' || Array.isArray(value)) return value;
  return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, respell(v)])) as T;
}

/** What Ant Design's Vietnamese leaves in English. */
function complete(locale: typeof viVN): typeof viVN {
  const p = texts.parts;
  const time = { hourSelect: p.hour, minuteSelect: p.minute, secondSelect: p.second, meridiemSelect: p.meridiem };
  return {
    ...locale,
    global: { ...locale.global, clear: p.clear },
    DatePicker: locale.DatePicker && { ...locale.DatePicker, lang: { ...locale.DatePicker.lang, ...time } },
  } as typeof viVN;
}

/** The texts of Ant Design's own parts (OK, Cancel, empty tables), by language. */
export const antdLocales: Record<Locale, typeof enUS> = { en: enUS, vi: complete(respell(viVN)) };
