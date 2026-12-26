import { decodeCsv, delimiterOf, parseCsv, readCommaCsv, toCommaCsv } from '../lib/csvInput';

const file = (bytes: number[] | string) => new Blob([typeof bytes === 'string' ? bytes : new Uint8Array(bytes)]);

describe('CSV files as spreadsheet apps write them', () => {
  it('sends a comma file as it is', () => {
    const text = '\uFEFFuserPrincipalName,licenses\r\nlan@example.test,a;b;c\r\n';
    expect(toCommaCsv(text)).toBe(text);
  });

  it('turns semicolons and tabs into commas and keeps what the cells say', () => {
    expect(toCommaCsv('userPrincipalName;displayName;licenses\r\nlan@example.test;Nguyễn, Lan;"a;b"\r\n')).toBe('userPrincipalName,displayName,licenses\r\nlan@example.test,"Nguyễn, Lan",a;b\r\n');
    expect(toCommaCsv('a\tb\n1\t"x ""y"""')).toBe('a,b\r\n1,"x ""y"""\r\n');
  });

  it('leaves phone numbers alone', () => {
    expect(toCommaCsv('displayName;phone\nLan;+84 24 1234')).toContain('Lan,+84 24 1234');
  });

  it('counts separators in the header only, outside quotes', () => {
    expect(delimiterOf('"a,b,c";d\n1,2,3,4')).toBe(';');
    expect(delimiterOf('email\nx@y.test')).toBe(',');
  });

  it('keeps line breaks in a cell and the line each row starts on', () => {
    expect(parseCsv('a,b\n"one\ntwo",2\n\n3,4')).toEqual([
      { line: 1, cells: ['a', 'b'] },
      { line: 2, cells: ['one\ntwo', '2'] },
      { line: 5, cells: ['3', '4'] },
    ]);
  });

  it('reads UTF-16 and the Vietnamese Windows code page', async () => {
    expect(await readCommaCsv(file([0xff, 0xfe, 0x61, 0, 0x09, 0, 0xbf, 0x1e]))).toBe('a,ế\r\n');
    // "ê" and a separate acute accent in windows-1258.
    expect(decodeCsv(new Uint8Array([0x48, 0x75, 0xea, 0xec]))).toBe('Huế');
    expect(decodeCsv(new TextEncoder().encode('Huế'))).toBe('Huế');
  });
});
