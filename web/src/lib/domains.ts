/** The domain a new address gets when the admin has not picked one: BlueID's default, else the first verified one. */
export function defaultDomainOf(domains: ReadonlyArray<{ name: string; isDefault: boolean }>): string | undefined {
  return domains.find((d) => d.isDefault)?.name ?? domains[0]?.name;
}

/**
 * The domain to submit. A form's initial value is read once and the domain list can arrive after the form is shown,
 * so an empty field falls back to the default instead of failing (or being filled only after the click).
 */
export function domainOrDefault(chosen: string | null | undefined, fallback: string | undefined): string | undefined {
  return chosen || fallback;
}
