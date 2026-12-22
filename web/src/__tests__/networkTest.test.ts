import { describe, expect, it } from 'vitest';
import { grade, jitter, mbps, median } from '../lib/networkTest';

describe('connectivity test', () => {
  it('takes the middle answer, so one slow one does not decide', () => {
    expect(median([40, 900, 50])).toBe(50);
    expect(median([40, 60])).toBe(50);
    expect(median([])).toBe(0);
  });
  it('measures the change between answers', () => {
    expect(jitter([50, 60, 40])).toBe(15);
    expect(jitter([50])).toBe(0);
  });
  it('turns bytes and milliseconds into megabits per second', () => {
    expect(mbps(1_000_000, 800)).toBe(10);
    expect(mbps(1, 0)).toBe(0);
  });
  it('grades low numbers as good for time and high ones for speed', () => {
    expect(grade.response(150)).toBe('good');
    expect(grade.response(301)).toBe('poor');
    expect(grade.failed(10)).toBe('fair');
    expect(grade.download(10)).toBe('good');
    expect(grade.upload(0.5)).toBe('poor');
  });
});
