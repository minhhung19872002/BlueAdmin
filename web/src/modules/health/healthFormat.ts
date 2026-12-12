// Shared by the lazily loaded Health page, the home cards and the operator pages (own module keeps the page out of the main bundle).

export const statusColor: Record<string, string> = { Operational: 'success', Advisory: 'processing', Degraded: 'warning', Interrupted: 'error' };

export function serviceName(t: (k: string) => string, s: { service: string; name?: string | null }) {
  return s.name ?? t(`systems.${s.service}`);
}
