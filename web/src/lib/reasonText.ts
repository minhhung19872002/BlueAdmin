import type { TFunction } from 'i18next';
import { errorText } from '../components/Gated';

const sourceStates = new Set(['Unsupported', 'Unavailable', 'Forbidden', 'NotFound', 'Rejected', 'Incompatible', 'NotConfigured', 'TokenUnavailable']);

/**
 * Why one item of a background operation (or one step of adding a person) did not work. The server sends an error code, the state of
 * the system asked when it gave no code, or, for an added person, "license_failed <sku>:<code> …" or "profile_failed <code>".
 */
export function reasonText(t: TFunction, code: string | null | undefined, system = t('systems.ID')): string {
  if (!code) return '';
  if (code.startsWith('license_failed ')) {
    return code
      .slice('license_failed '.length)
      .split(' ')
      .map((part) => {
        const at = part.indexOf(':');
        return t('operation.licenseFailed', { sku: at < 0 ? part : part.slice(0, at), reason: at < 0 ? '' : reasonText(t, part.slice(at + 1), system) });
      })
      .join(' ');
  }
  if (code.startsWith('profile_failed ')) return t('operation.profileFailed', { reason: reasonText(t, code.slice('profile_failed '.length), system) });
  return sourceStates.has(code) ? t(`state.${code}`, { system }) : errorText(t, { code });
}
