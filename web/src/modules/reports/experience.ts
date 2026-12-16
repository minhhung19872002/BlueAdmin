import type { ActiveUsers } from '../../api/insights';
import type { FeedbackRow } from '../../api/feedback';

export interface ExperienceRow {
  product: string;
  name: string;
  /** Active people on the last day the product reported, null when it did not report. */
  active: number | null;
  /** Change from the first to the last reported day of the period, null when fewer than two days. */
  change: number | null;
  feedback: number;
  averageRating: number | null;
  problems: number;
}

/**
 * Experience insights (docs/11 M-012): each product's use (active people, A-080) next to how people feel about it (feedback, A-103).
 * Products that only sent feedback still get a row.
 */
export function experienceRows(active: ActiveUsers | undefined, feedback: FeedbackRow[]): ExperienceRow[] {
  const rows = new Map<string, ExperienceRow>();
  for (const s of active?.series ?? []) {
    const values = (s.values.value ?? []).filter((v): v is number => v !== null);
    rows.set(s.product, {
      product: s.product,
      name: s.name,
      active: values.length ? values[values.length - 1] : null,
      change: values.length >= 2 ? values[values.length - 1] - values[0] : null,
      feedback: 0,
      averageRating: null,
      problems: 0,
    });
  }
  const sums = new Map<string, { sum: number; n: number }>();
  for (const f of feedback) {
    const row = rows.get(f.service) ?? { product: f.service, name: f.serviceName, active: null, change: null, feedback: 0, averageRating: null, problems: 0 };
    row.feedback++;
    if (f.item.kind === 'PROBLEM') row.problems++;
    if (f.item.rating !== null) {
      const s = sums.get(f.service) ?? { sum: 0, n: 0 };
      s.sum += f.item.rating;
      s.n++;
      sums.set(f.service, s);
    }
    rows.set(f.service, row);
  }
  for (const [k, s] of sums) {
    const row = rows.get(k);
    if (row) row.averageRating = s.sum / s.n;
  }
  return [...rows.values()];
}
