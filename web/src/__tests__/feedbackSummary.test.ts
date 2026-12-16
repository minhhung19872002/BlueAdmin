import { describe, expect, it } from 'vitest';
import { feedbackSummary } from '../modules/health/FeedbackSummary';
import type { FeedbackRow } from '../api/feedback';

const row = (service: string, kind: 'PRAISE' | 'PROBLEM' | 'SUGGESTION', rating: number | null, area: string | null): FeedbackRow => ({
  service,
  serviceName: service,
  item: { id: Math.random().toString(), submittedAt: '2026-12-01T00:00:00Z', kind, rating, text: '', area, areaLabel: null, platform: null, appVersion: null, contactAllowed: false, user: null },
});

describe('feedbackSummary (docs/11 M-290)', () => {
  it('groups by product and area, averages only rated items and counts kinds', () => {
    const s = feedbackSummary([row('MAIL', 'PROBLEM', 2, 'inbox'), row('MAIL', 'PRAISE', 5, 'inbox'), row('MAIL', 'SUGGESTION', null, 'inbox'), row('CHAT', 'PRAISE', 4, null)], '—');
    expect(s.map((x) => [x.serviceName, x.area, x.count])).toEqual([['MAIL', 'inbox', 3], ['CHAT', '—', 1]]);
    const mail = s[0];
    expect(mail.ratingSum / mail.rated).toBe(3.5);
    expect([mail.PROBLEM, mail.SUGGESTION, mail.PRAISE]).toEqual([1, 1, 1]);
  });
});
