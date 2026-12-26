/** The value to type at the DNS provider: numbers in front (MX, SRV) only when the record has them, no stray space otherwise. */
export const recordValue = (r: { priority?: number | null; weight?: number | null; port?: number | null; value: string }): string =>
  [r.priority, r.weight, r.port, r.value].filter((x) => x !== null && x !== undefined).join(' ');

/** Turns one service of a domain on or off and leaves its other services as they are. */
export const withService = (services: readonly string[] | null | undefined, service: string, on: boolean): string[] => {
  const others = (services ?? []).filter((s) => s !== service);
  return on ? [...others, service] : others;
};
