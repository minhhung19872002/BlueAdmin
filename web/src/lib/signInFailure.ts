import type { TFunction } from 'i18next';

/** Families of codes whose ending names a technical cause; it stays visible, because support needs it. */
const families: [string, RegExp][] = [
  ['passkey', /^passkey_/],
  ['certificate', /^certificate_/],
  ['federation', /^(federat(ion|ed)_|oidc_|saml_|provider_settings_)/],
];

/** Why a sign-in did not work: the codes of BlueID's sign-in log (contract 8.7). A code this page does not know is shown as it came. */
export function signInFailure(t: TFunction, code: string | null | undefined): string {
  if (!code) return '';
  const known = t(`signInFailure.${code}`, { defaultValue: '' });
  if (known) return known;
  if (code.startsWith('reset_')) return t('signInFailure.reset', { reason: signInFailure(t, code.slice('reset_'.length)) });
  const family = families.find(([, pattern]) => pattern.test(code));
  return family ? t(`signInFailure.${family[0]}`, { code }) : code;
}
