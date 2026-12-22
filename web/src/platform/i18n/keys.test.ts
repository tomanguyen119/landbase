import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative, resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import vi from './vi.json';

// Every literal t('ns.key') in the source must resolve to a string (or to its _one/_other plural forms) – a missing key or a key that
// names an object renders the raw key on screen (found in the browser: property.view was both a label and a group).
const src = resolve(__dirname, '../..');
const files = (dir: string): string[] =>
  readdirSync(dir).flatMap((n) => {
    const p = join(dir, n);
    return statSync(p).isDirectory() ? files(p) : /\.(ts|tsx)$/.test(n) && !/\.test\./.test(n) ? [p] : [];
  });

const lookup = (key: string): unknown =>
  key.split('.').reduce<unknown>((cur, part) => (cur && typeof cur === 'object' ? (cur as Record<string, unknown>)[part] : undefined), vi);

const resolves = (key: string) => typeof lookup(key) === 'string' || (typeof lookup(`${key}_one`) === 'string' && typeof lookup(`${key}_other`) === 'string');

describe('i18n keys used in the source', () => {
  it('resolve to Vietnamese text', () => {
    const broken: string[] = [];
    for (const f of files(src))
      for (const m of readFileSync(f, 'utf8').matchAll(/\bt\(\s*'([a-zA-Z]\w*(?:\.[\w-]+)+)'/g))
        if (!resolves(m[1]!)) broken.push(`${relative(src, f)}: ${m[1]}`);
    expect(broken).toEqual([]);
  });
});

describe('English translation', () => {
  const flat = (o: Record<string, unknown>, p = ''): Record<string, string> =>
    Object.fromEntries(Object.entries(o).flatMap(([k, v]) => (typeof v === 'object' && v ? Object.entries(flat(v as Record<string, unknown>, `${p}${k}.`)) : [[`${p}${k}`, String(v)]])));
  it('has every Vietnamese key with the same {{placeholders}}', async () => {
    const en = flat((await import('./en.json')).default as Record<string, unknown>);
    const vis = flat(vi as Record<string, unknown>);
    const vars = (s: string) => [...s.matchAll(/\{\{\s*(\w+)[^}]*\}\}/g)].map((m) => m[1]).sort().join(',');
    const problems = Object.keys(vis).filter((k) => en[k] === undefined || vars(en[k]!) !== vars(vis[k]!));
    expect(problems).toEqual([]);
  });
});
