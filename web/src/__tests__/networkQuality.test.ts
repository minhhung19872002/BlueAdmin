import { describe, expect, it } from 'vitest';
import { goodShare, sessionGrade } from '../lib/networkQuality';

describe('connection quality of an office', () => {
  it('is the share of sessions that were not poor', () => {
    expect(goodShare(0, 0)).toBeNull();
    expect(goodShare(60, 17)).toBe(71.7);
    expect(goodShare(5, 9)).toBe(0);
  });

  it('is graded, and has no grade without sessions', () => {
    expect(sessionGrade(0, 0)).toBeNull();
    expect(sessionGrade(100, 5)).toBe('good');
    expect(sessionGrade(100, 6)).toBe('fair');
    expect(sessionGrade(100, 15)).toBe('fair');
    expect(sessionGrade(100, 16)).toBe('poor');
  });
});
