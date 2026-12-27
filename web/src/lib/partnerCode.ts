const KEY = 'ba-partner-code';
const PATH = '/settings/partners/accept';

/**
 * The code of a partner's invitation comes after '#' in its link, so no server or log sees it. It is taken out of the address before the
 * page is drawn and kept in this tab: the way through the sign-in would lose what follows '#'.
 */
export function takePartnerCode(): void {
  const { pathname, search, hash } = window.location;
  if (pathname !== PATH || hash.length < 2) return;
  try {
    sessionStorage.setItem(KEY, decodeURIComponent(hash.slice(1)));
    window.history.replaceState(window.history.state, '', pathname + search);
  } catch {
    // No storage, or not a code: the admin pastes the link.
  }
}

export function keptPartnerCode(): string {
  try {
    return sessionStorage.getItem(KEY) ?? '';
  } catch {
    return '';
  }
}

export function dropPartnerCode(): void {
  try {
    sessionStorage.removeItem(KEY);
  } catch {
    // Nothing was kept.
  }
}

/** The code in what was pasted: the whole link or the code alone. */
export function codeOf(text: string): string {
  const s = text.trim();
  const at = s.indexOf('#');
  if (at < 0) return s;
  try {
    return decodeURIComponent(s.slice(at + 1));
  } catch {
    return s.slice(at + 1);
  }
}
