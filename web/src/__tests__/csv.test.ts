import { describe, expect, it } from 'vitest';
import { csvCell, toCsv } from '../lib/csv';

describe('csv', () => {
  it('quotes commas, quotes and line breaks', () => {
    expect(csvCell('plain')).toBe('plain');
    expect(csvCell('a,b')).toBe('"a,b"');
    expect(csvCell('say "hi"')).toBe('"say ""hi"""');
    expect(csvCell('two\nlines')).toBe('"two\nlines"');
  });

  it('neutralises formulas', () => {
    expect(csvCell('=SUM(A1)')).toBe("'=SUM(A1)");
    expect(csvCell('+1')).toBe("'+1");
    expect(csvCell('@x')).toBe("'@x");
  });

  it('writes a BOM and CRLF rows', () => {
    expect(toCsv([['Step', 'Status'], ['Bật MFA', 'To do']])).toBe('\uFEFFStep,Status\r\nBật MFA,To do\r\n');
  });
});
