import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative } from 'node:path';
import en from '../i18n/en.json';
import vi from '../i18n/vi.json';

const src = join(__dirname, '..');
const repo = join(src, '..', '..');

function files(dir: string, ext: RegExp): string[] {
  return readdirSync(dir).flatMap((f) => {
    const p = join(dir, f);
    if (statSync(p).isDirectory()) return f === '__tests__' ? [] : files(p, ext);
    return ext.test(f) ? [p] : [];
  });
}

const texts = new Map<string, string>();

function read(file: string): string {
  let text = texts.get(file);
  if (text === undefined) texts.set(file, (text = readFileSync(file, 'utf8')));
  return text;
}

// The first read of every source file waits for the disk (and a virus scanner), which on a busy machine takes longer than one test may.
beforeAll(() => files(src, /\.(tsx?|css)$/).forEach(read), 120_000);

function keys(obj: unknown, prefix = ''): string[] {
  return Object.entries(obj as Record<string, unknown>).flatMap(([k, v]) =>
    v !== null && typeof v === 'object' ? keys(v, `${prefix}${k}.`) : [`${prefix}${k}`],
  );
}

describe('translations', () => {
  it('en and vi have the same keys', () => {
    expect(keys(vi).sort()).toEqual(keys(en).sort());
  });

  it('en and vi fill in the same values', () => {
    const flat = (o: unknown, prefix = ''): [string, string][] =>
      Object.entries(o as Record<string, unknown>).flatMap(([k, v]) =>
        v !== null && typeof v === 'object' ? flat(v, `${prefix}${k}.`) : [[prefix + k, [...new Set(String(v).match(/{{.*?}}/g) ?? [])].sort().join()] as [string, string]],
      );
    expect(Object.fromEntries(flat(vi))).toEqual(Object.fromEntries(flat(en)));
  });

  it('no empty translation', () => {
    const values = (o: unknown): unknown[] => Object.values(o as Record<string, unknown>).flatMap((v) => (v !== null && typeof v === 'object' ? values(v) : [v]));
    for (const v of [...values(en), ...values(vi)]) expect(typeof v === 'string' && v.trim().length > 0).toBe(true);
  });

  it('every navigation key of the server has a label', () => {
    const nav = readFileSync(join(repo, 'src', 'BlueAdmin.Application', 'Security', 'Navigation.cs'), 'utf8');
    const navKeys = [...nav.matchAll(/(?:Leaf|new)\("([a-z.]+)"/g)].map((m) => m[1]);
    expect(navKeys.length).toBeGreaterThan(10);
    const nested = (en as { nav: Record<string, string> }).nav;
    for (const k of navKeys) expect(nested[k], k).toBeTruthy();
  });

  it('every t() key used in code exists in en', () => {
    const all = new Set(keys(en));
    const parents = new Set([...all].flatMap((k) => k.split('.').map((_, i, parts) => parts.slice(0, i).join('.'))));
    const missing: string[] = [];
    for (const f of files(src, /\.tsx?$/)) {
      for (const m of read(f).matchAll(/\bt\(\s*['"]([a-zA-Z0-9_.]+)['"]/g)) {
        // A plural key ("x" with { count }) lives as x_one / x_other.
        if (!all.has(m[1]) && !all.has(`${m[1]}_other`) && !parents.has(m[1]!)) missing.push(`${relative(src, f)}: ${m[1]}`);
      }
    }
    expect(missing).toEqual([]);
  });
});

describe('dates', () => {
  it("are shown in the admin's time zone, never the browser's (use useWhen or lib/format)", () => {
    const offenders = files(src, /\.tsx?$/).filter((f) => /new Date\([^;]*?\)\s*\.toLocale(Date|Time)?String\(/.test(read(f)));
    expect(offenders.map((f) => relative(src, f))).toEqual([]);
  });
});

describe('no hardcoded presentation', () => {
  it('colours live only in theme/tokens.ts', () => {
    const offenders: string[] = [];
    for (const f of files(src, /\.(tsx?|css)$/)) {
      if (relative(src, f).split('\\').join('/') === 'theme/tokens.ts') continue;
      const text = read(f);
      if (/#[0-9a-fA-F]{3,8}\b(?![\w-])/.test(text.replace(/href="#main"/g, '').replace(/id="main"/g, '')) || /\brgba?\(|\bhsla?\(/.test(text)) {
        offenders.push(relative(src, f));
      }
    }
    expect(offenders).toEqual([]);
  });

  it('no display text written in JSX', () => {
    const offenders: string[] = [];
    for (const f of files(src, /\.tsx$/)) {
      const text = read(f);
      for (const m of text.matchAll(/>\s*([A-Za-zÀ-ỹ][^<>{}\n]*?)\s*<\//g)) {
        if (/^[a-z]+(\.[a-z]+)*$/.test(m[1]) && m[1].includes('.')) continue;
        offenders.push(`${relative(src, f)}: ${m[1]}`);
      }
      for (const m of text.matchAll(/\b(?:title|placeholder|aria-label|label|message|description)="([^"]+)"/g)) {
        offenders.push(`${relative(src, f)}: ${m[1]}`);
      }
    }
    expect(offenders).toEqual([]);
  });
});
