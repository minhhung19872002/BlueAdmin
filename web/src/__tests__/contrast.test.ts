import { describe, expect, it } from 'vitest';
import { contrast, readableWithWhite } from '../lib/contrast';

describe('contrast', () => {
  it('goes from 1 to 21 and does not depend on the order', () => {
    expect(contrast('#000000', '#ffffff')).toBeCloseTo(21, 5);
    expect(contrast('#ffffff', '#000000')).toBeCloseTo(21, 5);
    expect(contrast('#336699', '#336699')).toBeCloseTo(1, 5);
  });

  it('accepts a color exactly when white text on it reaches 4.5 to 1', () => {
    expect(readableWithWhite('#767676')).toBe(true);
    expect(readableWithWhite('#777777')).toBe(false);
    expect(readableWithWhite('#FFD700')).toBe(false);
  });
});
