import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import vi from '../i18n/vi.json';
import { navigation } from '../../shells/internal/navigation';
import { GUIDES, guideFor } from './guides';

/**
 * Docs check (ADR-098): the user guides stay in step with the product.
 * - every guide file is declared, and every module guide has the seven required sections;
 * - an error code in the first column of a "Lỗi thường gặp" table exists in vi.json (the message the user really sees);
 * - every internal menu item has a guide that names the menu entry with its Vietnamese label;
 * - a BQ code exists in BUSINESS_QUESTIONS.md; a rule / setting code quoted in the setup guide exists in the backend source.
 */
const root = resolve(__dirname, '../../../..');
const docs = join(root, 'docs/user-guide');
const read = (slug: string) => readFileSync(join(docs, `${slug}.md`), 'utf8');
const errors = (vi as unknown as { errors: Record<string, string> }).errors;
const label = (key: string) => key.split('.').reduce<unknown>((o, p) => (o as Record<string, unknown>)?.[p], vi) as string;

const REQUIRED = ['Ai sử dụng', 'Màn hình chính', 'Các thao tác chính', 'Phê duyệt và kiểm soát bốn mắt', 'Lỗi thường gặp',
  'Thiết lập cần làm trước', 'Câu hỏi nghiệp vụ còn mở'];
const modules = GUIDES.filter((g) => g.slug !== 'index' && g.slug !== '00-thiet-lap-ban-dau');

/** The text of a "## title" section, up to the next "## ". */
const section = (md: string, title: string) => {
  const start = md.indexOf(`\n## ${title}`);
  if (start < 0) return '';
  const end = md.indexOf('\n## ', start + 4);
  return md.slice(start, end < 0 ? undefined : end);
};
const codes = (text: string) => [...text.matchAll(/`([A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+|[A-Z]{4,})`/g)].map((m) => m[1]!);

const csFiles = (dir: string): string[] =>
  readdirSync(dir).flatMap((n) => {
    const p = join(dir, n);
    return statSync(p).isDirectory() ? (n === 'bin' || n === 'obj' ? [] : csFiles(p)) : n.endsWith('.cs') ? [p] : [];
  });

describe('user guides (docs check)', () => {
  it('declares exactly the guide files of docs/user-guide', () => {
    const files = readdirSync(docs).filter((n) => n.endsWith('.md')).map((n) => n.replace(/\.md$/, '')).sort();
    expect(files).toEqual(GUIDES.map((g) => g.slug).sort());
  });

  it('the index links every guide', () => {
    const index = read('index');
    for (const g of GUIDES.filter((x) => x.slug !== 'index')) expect(index, g.slug).toContain(`(${g.slug}.md)`);
  });

  it.each(modules.map((g) => g.slug))('%s has the required sections', (slug) => {
    const md = read(slug);
    for (const title of REQUIRED) expect(md, `${slug}: ## ${title}`).toContain(`\n## ${title}`);
    expect(section(md, 'Các thao tác chính'), `${slug}: at least one procedure`).toMatch(/\n### /);
  });

  it('quotes only error codes that exist in vi.json', () => {
    const missing: string[] = [];
    for (const g of modules) {
      // Only the first column ("Mã lỗi") of the error tables: the fix column may name rule codes.
      const firstCells = section(read(g.slug), 'Lỗi thường gặp').split('\n').filter((l) => l.startsWith('|')).map((l) => l.split('|')[1] ?? '');
      for (const c of codes(firstCells.join('\n'))) if (!(c in errors)) missing.push(`${g.slug}: ${c}`);
    }
    expect(missing).toEqual([]);
  });

  it('every menu item has a guide that names it', () => {
    const missing: string[] = [];
    for (const g of navigation) for (const i of g.items) {
      const text = label(i.label);
      if (!read(guideFor(i.to)).includes(text)) missing.push(`${i.to} → ${guideFor(i.to)}: "${text}"`);
    }
    expect(missing).toEqual([]);
  });

  it('quotes only existing business questions', () => {
    const bq = readFileSync(join(root, 'docs/architecture/BUSINESS_QUESTIONS.md'), 'utf8');
    const known = new Set([...bq.matchAll(/\bBQ-(\d+)\b/g)].map((m) => m[1]));
    const missing: string[] = [];
    for (const g of GUIDES) for (const m of read(g.slug).matchAll(/\bBQ-(\d+)\b/g)) if (!known.has(m[1])) missing.push(`${g.slug}: BQ-${m[1]}`);
    expect(missing).toEqual([]);
  });

  it('the setup guide quotes only rule and setting codes that exist in the backend', () => {
    const source = csFiles(join(root, 'src')).map((f) => readFileSync(f, 'utf8')).join('\n');
    const missing = [...new Set(codes(read('00-thiet-lap-ban-dau')))].filter((c) => !source.includes(`"${c}"`));
    expect(missing).toEqual([]);
  });
});
