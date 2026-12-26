/** The part before "@" as the server accepts it (CreateUserHandler.LocalPart): starts and ends with a letter or digit, 64 at most, no "..". */
export const localPartPattern = /^(?!.*\.\.)[A-Za-z0-9](?:[A-Za-z0-9._%+'-]{0,62}[A-Za-z0-9])?$/;

/** A country code as typed: letters only, in capitals. */
export const countryCode = (v: unknown): string => (typeof v === 'string' ? v.toUpperCase().replace(/[^A-Z]/g, '') : '');

/** A whole country code; one letter alone is refused by the server. */
export const countryCodePattern = /^[A-Z]{2}$/;

export const joinedName = (familyName?: string, givenName?: string): string => [familyName, givenName].filter(Boolean).join(' ');

/** The display name after the first or last name changed: it follows them only while it is empty or still the one made from them. */
export function followName(displayName: string | undefined, before: string, after: string): string {
  return !displayName || displayName === before ? after : displayName;
}
