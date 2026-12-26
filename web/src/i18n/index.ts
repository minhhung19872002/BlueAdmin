import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import en from './en.json';
import vi from './vi.json';

export const supportedLocales = ['en', 'vi'] as const;
export type Locale = (typeof supportedLocales)[number];

export function normalizeLocale(value: string | null | undefined): Locale {
  return value?.toLowerCase().startsWith('vi') ? 'vi' : 'en';
}

const lastKey = 'ba-locale';

/** The language this browser showed last: the pages before /api/me answers and after signing out have no other way to know it. */
function lastLocale(): Locale {
  try {
    return normalizeLocale(localStorage.getItem(lastKey));
  } catch {
    return 'en';
  }
}

function describeDocument(lng: Locale): void {
  document.documentElement.lang = lng;
  document.documentElement.dir = i18n.dir(lng);
}

void i18n.use(initReactI18next).init({
  resources: { en: { translation: en }, vi: { translation: vi } },
  // English until the admin picks a language (the saved preference arrives with /api/me); the browser language is not used.
  lng: lastLocale(),
  fallbackLng: 'en',
  interpolation: { escapeValue: false },
  returnNull: false,
});
describeDocument(normalizeLocale(i18n.language));

/** Sets language and writing direction of the document (RTL-ready, spec 0.8). */
export async function applyLocale(locale: string): Promise<void> {
  const lng = normalizeLocale(locale);
  if (i18n.language !== lng) await i18n.changeLanguage(lng);
  describeDocument(lng);
  try {
    localStorage.setItem(lastKey, lng);
  } catch {
    // Storage is off in this browser: the next page starts in English until /api/me answers.
  }
}

export default i18n;
