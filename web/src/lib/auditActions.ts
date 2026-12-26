import type { TFunction } from 'i18next';
import type { AuditEntry } from '../api/insights';
import i18n, { supportedLocales } from '../i18n';
import en from '../i18n/en.json';

/** The actions BlueAdmin itself records, by code. */
const codes = Object.keys(en.audit.name);

/** What an entry is called: the product's own label, else BlueAdmin's name for its own action, else the code. */
export function actionName(t: TFunction, e: Pick<AuditEntry, 'service' | 'action' | 'actionLabel'>): string {
  if (e.actionLabel) return e.actionLabel;
  // Another service may use the same code for something else.
  return e.service === 'ADMIN' && codes.includes(e.action) ? t(`audit.name.${e.action}`) : e.action;
}

/** BlueAdmin's actions to pick from, by name. */
export function actionOptions(t: TFunction, locale: string): { value: string; code: string }[] {
  return codes.map((code) => ({ value: t(`audit.name.${code}`), code })).sort((a, b) => a.value.localeCompare(b.value, locale));
}

/** The code to search for: that of a name (in any language, it may have been picked before switching), else what was typed. */
export function actionCode(text: string | undefined): string {
  const typed = (text ?? '').trim();
  const same = typed.toLowerCase();
  return codes.find((code) => supportedLocales.some((lng) => i18n.getFixedT(lng)(`audit.name.${code}`).toLowerCase() === same)) ?? typed;
}
