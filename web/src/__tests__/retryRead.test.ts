import { describe, expect, it } from 'vitest';
import { ApiError } from '../api/client';
import { retryRead } from '../lib/retryRead';

describe('asking again after a failed read', () => {
  it('waits out a store that is away for a moment', () => {
    const away = new ApiError(503, 'temporarily_unavailable');
    expect([0, 1, 2, 3].map((n) => retryRead(n, away))).toEqual([true, true, true, false]);
  });

  it('asks once more after anything else', () => {
    for (const e of [new ApiError(503, 'source_unavailable'), new ApiError(403, 'forbidden'), new TypeError('failed to fetch')])
      expect([0, 1].map((n) => retryRead(n, e))).toEqual([true, false]);
  });
});
