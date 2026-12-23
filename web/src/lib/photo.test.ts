import { describe, expect, it } from 'vitest';
import { centerSquare } from './photo';

describe('centerSquare', () => {
  it('takes the middle of a wide and of a tall picture', () => {
    expect(centerSquare(400, 200)).toEqual({ x: 100, y: 0, side: 200 });
    expect(centerSquare(200, 401)).toEqual({ x: 0, y: 100, side: 200 });
  });
  it('keeps a square as it is', () => {
    expect(centerSquare(50, 50)).toEqual({ x: 0, y: 0, side: 50 });
  });
});
