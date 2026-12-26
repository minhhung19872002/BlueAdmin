/**
 * CSV files people choose, as spreadsheet apps really write them: comma, semicolon (Excel where the comma is the decimal sign,
 * Vietnamese included) or tab between cells, in UTF-8, UTF-16 ("Unicode text") or the Windows code page of older Excel versions.
 */

export function decodeCsv(bytes: Uint8Array): string {
  if (bytes[0] === 0xff && bytes[1] === 0xfe) return new TextDecoder('utf-16le').decode(bytes);
  if (bytes[0] === 0xfe && bytes[1] === 0xff) return new TextDecoder('utf-16be').decode(bytes);
  try {
    return new TextDecoder('utf-8', { fatal: true }).decode(bytes);
  } catch {
    // Windows-1258 writes Vietnamese tone marks as separate characters: composed again here.
    return new TextDecoder('windows-1258').decode(bytes).normalize('NFC');
  }
}

type Delimiter = ',' | ';' | '\t';

/** The separator used most in the header row, outside quotes; a comma when none is. */
export function delimiterOf(text: string): Delimiter {
  const count: Record<Delimiter, number> = { ',': 0, ';': 0, '\t': 0 };
  let quoted = false;
  for (const c of text.replace(/^\uFEFF/, '').trimStart()) {
    if (c === '"') quoted = !quoted;
    else if (!quoted && (c === '\n' || c === '\r')) break;
    else if (!quoted && c in count) count[c as Delimiter]++;
  }
  return (['\t', ';'] as const).reduce<Delimiter>((best, d) => (count[d] > count[best] ? d : best), ',');
}

export interface CsvRecord {
  /** Line of the file the row starts on, from 1. */
  line: number;
  cells: string[];
}

/** RFC 4180 rows with any of the three separators; a quoted cell may hold separators, quotes and line breaks. Empty lines are left out. */
export function parseCsv(text: string, delimiter: Delimiter = delimiterOf(text)): CsvRecord[] {
  const s = text.replace(/^\uFEFF/, '').replace(/\r\n?/g, '\n');
  const records: CsvRecord[] = [];
  let cells: string[] = [];
  let cell = '';
  let quoted = false;
  let line = 1;
  let start = 1;
  const endRow = () => {
    cells.push(cell);
    if (cells.some((c) => c.trim() !== '')) records.push({ line: start, cells });
    cells = [];
    cell = '';
  };
  for (let i = 0; i < s.length; i++) {
    const c = s[i];
    if (c === '\n') line++;
    if (quoted) {
      if (c === '"' && s[i + 1] === '"') {
        cell += '"';
        i++;
      } else if (c === '"') quoted = false;
      else cell += c;
    } else if (c === '"' && cell.trim() === '') {
      cell = '';
      quoted = true;
    } else if (c === delimiter) {
      cells.push(cell);
      cell = '';
    } else if (c === '\n') {
      endRow();
      start = line;
    } else cell += c;
  }
  endRow();
  return records;
}

const quote = (v: string) => (/[",\r\n]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v);

/** The same rows separated by commas, the form the server reads. A file that already uses commas is sent as it is. */
export function toCommaCsv(text: string): string {
  const delimiter = delimiterOf(text);
  if (delimiter === ',') return text;
  return parseCsv(text, delimiter).map((r) => r.cells.map(quote).join(',')).join('\r\n') + '\r\n';
}

export const readCsvText = async (file: Blob): Promise<string> => decodeCsv(new Uint8Array(await file.arrayBuffer()));

/** A chosen file, ready for the server. */
export const readCommaCsv = async (file: Blob): Promise<string> => toCommaCsv(await readCsvText(file));
