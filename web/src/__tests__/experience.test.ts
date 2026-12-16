import { describe, expect, it } from 'vitest';
import { experienceRows } from '../modules/reports/experience';
import type { FeedbackRow } from '../api/feedback';

const fb = (service: string, kind: 'PRAISE' | 'PROBLEM' | 'SUGGESTION', rating: number | null): FeedbackRow => ({
  service,
  serviceName: service,
  item: { id: Math.random().toString(), submittedAt: '2026-12-01T00:00:00Z', kind, rating, text: '', area: null, areaLabel: null, platform: null, appVersion: null, contactAllowed: false, user: null },
});

describe('experienceRows (docs/11 M-012)', () => {
  it('puts the latest active count, its change and the feedback of each product together', () => {
    const rows = experienceRows(
      {
        period: 'D7',
        dates: ['a', 'b', 'c'],
        series: [
          { product: 'MAIL', name: 'BlueMail', values: { ok: true, value: [10, null, 14] } as never },
          { product: 'CHAT', name: 'BlueChat', values: { ok: false, value: null } as never },
        ],
      },
      [fb('MAIL', 'PROBLEM', 2), fb('MAIL', 'PRAISE', 4), fb('DRIVE', 'SUGGESTION', null)],
    );
    expect(rows).toEqual([
      { product: 'MAIL', name: 'BlueMail', active: 14, change: 4, feedback: 2, averageRating: 3, problems: 1 },
      { product: 'CHAT', name: 'BlueChat', active: null, change: null, feedback: 0, averageRating: null, problems: 0 },
      { product: 'DRIVE', name: 'DRIVE', active: null, change: null, feedback: 1, averageRating: null, problems: 0 },
    ]);
  });
});
