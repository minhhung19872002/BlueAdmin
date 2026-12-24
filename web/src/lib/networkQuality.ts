export type SessionGrade = 'good' | 'fair' | 'poor';

/** Share of sessions that were not poor, in percent with one decimal; null without sessions. */
export const goodShare = (sessions: number, poor: number): number | null => (sessions > 0 ? Math.round(1000 - (Math.min(poor, sessions) * 1000) / sessions) / 10 : null);

/** Good from 95 %, fair from 85 %. */
export function sessionGrade(sessions: number, poor: number): SessionGrade | null {
  const good = goodShare(sessions, poor);
  return good === null ? null : good >= 95 ? 'good' : good >= 85 ? 'fair' : 'poor';
}
