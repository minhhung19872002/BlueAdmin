/** BlueID's self-service password reset policy (contract 1.25) as the settings form edits it. */
export interface ResetPolicy {
  enabled?: boolean;
  appliesTo?: 'ALL' | 'GROUPS';
  groupIds?: string[];
  emailMethods?: string[];
  secondFactor?: 'IF_REGISTERED' | 'REQUIRED';
}

/** The order BlueID tries them in: the alternate address, then the primary one. */
export const resetMethods = ['ALTERNATE_EMAIL', 'PRIMARY_EMAIL'] as const;

/**
 * The fields of the policy to send. Turned off, the form shows only the switch: the groups and methods it no longer holds must stay
 * as they are, not be sent empty.
 */
export function resetPolicyChange(policy: ResetPolicy, form: ResetPolicy): Record<string, unknown> {
  const next: ResetPolicy = form.enabled
    ? { ...form, emailMethods: resetMethods.filter((m) => (form.emailMethods ?? []).includes(m)), groupIds: form.appliesTo === 'GROUPS' ? (form.groupIds ?? []) : [] }
    : { enabled: false };
  return Object.fromEntries(Object.entries(next).filter(([k, x]) => JSON.stringify(x) !== JSON.stringify(policy[k as keyof ResetPolicy])));
}

/** A domain name such as partner.example: no address, no "https://", no "@". */
export const isDomainName = (v: string) => v.length <= 253 && /^[^\s.@/:]+(\.[^\s.@/:]+)+$/.test(v);

/** The picked color as #rrggbb, or null once cleared: antd then still gives the old color, made transparent. */
export const pickedColor = (c: { cleared?: unknown; toHexString: () => string } | null | undefined): string | null => (c && !c.cleared ? c.toHexString() : null);

/** What BlueID keeps of a SAML app that this page does not edit. A change replaces them, so they are sent back as they came. */
export interface SamlClaims {
  nameIdFormat: string | null;
  attributes: { name: string; value: string }[];
}

export function samlClaims(app: object): SamlClaims {
  const a = app as Partial<SamlClaims>;
  return { nameIdFormat: a.nameIdFormat ?? null, attributes: a.attributes ?? [] };
}
