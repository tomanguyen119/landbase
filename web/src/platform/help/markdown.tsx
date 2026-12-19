import { Fragment, type ReactNode } from 'react';
import { Link } from 'react-router';

/**
 * A deliberately small Markdown renderer for the user guides (ADR-098) – no new dependency and no raw HTML: the text becomes React
 * elements, so nothing in a guide can inject markup. Supports what the guides use: headings, paragraphs, lists (one nesting level by
 * indentation), tables, block quotes, fenced code, `code`, **bold** and [links](target). A link to another guide ("12-hop-dong.md")
 * opens it inside the help screen of the current shell.
 */
export type Block =
  | { kind: 'heading'; level: number; text: string; id: string }
  | { kind: 'paragraph'; text: string }
  | { kind: 'list'; ordered: boolean; items: { text: string; depth: number }[] }
  | { kind: 'table'; header: string[]; rows: string[][] }
  | { kind: 'quote'; text: string }
  | { kind: 'code'; text: string };

/** Heading anchor: unaccented, lower case, words joined by "-". */
export const slugify = (text: string) =>
  text.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'd').toLowerCase()
    .replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '');

const cells = (line: string) => line.trim().replace(/^\|/, '').replace(/\|$/, '').split(/(?<!\\)\|/).map((c) => c.trim().replace(/\\\|/g, '|'));
const isTableRule = (line: string) => /^\s*\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)*\|?\s*$/.test(line);
const listItem = /^(\s*)([-*]|\d+\.)\s+(.*)$/;

export function parseMarkdown(source: string): Block[] {
  const lines = source.replace(/\r\n?/g, '\n').split('\n');
  const blocks: Block[] = [];
  let i = 0;
  while (i < lines.length) {
    const line = lines[i]!;
    if (!line.trim()) { i++; continue; }
    if (line.startsWith('```')) {
      const body: string[] = [];
      i++;
      while (i < lines.length && !lines[i]!.startsWith('```')) body.push(lines[i++]!);
      i++;
      blocks.push({ kind: 'code', text: body.join('\n') });
      continue;
    }
    const h = /^(#{1,4})\s+(.*)$/.exec(line);
    if (h) { blocks.push({ kind: 'heading', level: h[1]!.length, text: h[2]!.trim(), id: slugify(h[2]!) }); i++; continue; }
    if (line.trimStart().startsWith('|') && i + 1 < lines.length && isTableRule(lines[i + 1]!)) {
      const header = cells(line);
      const rows: string[][] = [];
      i += 2;
      while (i < lines.length && lines[i]!.trimStart().startsWith('|')) rows.push(cells(lines[i++]!));
      blocks.push({ kind: 'table', header, rows });
      continue;
    }
    if (line.startsWith('>')) {
      const body: string[] = [];
      while (i < lines.length && lines[i]!.startsWith('>')) body.push(lines[i++]!.replace(/^>\s?/, ''));
      blocks.push({ kind: 'quote', text: body.join(' ') });
      continue;
    }
    const first = listItem.exec(line);
    if (first) {
      const ordered = /\d/.test(first[2]!);
      const items: { text: string; depth: number }[] = [];
      while (i < lines.length) {
        const m = listItem.exec(lines[i]!);
        const depth = m && m[1]!.length >= 2 ? 1 : 0;
        // A top-level item of the other kind (bullet after numbers or the reverse) starts a new list.
        if (m && depth === 0 && /\d/.test(m[2]!) !== ordered) break;
        if (m) { items.push({ text: m[3]!, depth }); i++; continue; }
        // A continuation line (indented, not blank) belongs to the previous item.
        if (lines[i]!.trim() && /^\s+/.test(lines[i]!) && items.length) { items[items.length - 1]!.text += ` ${lines[i]!.trim()}`; i++; continue; }
        break;
      }
      blocks.push({ kind: 'list', ordered, items });
      continue;
    }
    const body: string[] = [];
    while (i < lines.length && lines[i]!.trim() && !/^(#{1,4}\s|```|>|\s*([-*]|\d+\.)\s)/.test(lines[i]!) && !lines[i]!.trimStart().startsWith('|'))
      body.push(lines[i++]!.trim());
    if (body.length === 0) { blocks.push({ kind: 'paragraph', text: line.trim() }); i++; continue; }
    blocks.push({ kind: 'paragraph', text: body.join(' ') });
  }
  return blocks;
}

/** Where a link of a guide points: another guide (inside the help screen), an anchor, or an outside address. */
export function linkTarget(href: string, helpBase: string): { internal: boolean; to: string } {
  const guide = /^(?:\.\/)?([\w-]+)\.md(#[\w-]+)?$/.exec(href);
  if (guide) return { internal: true, to: `${helpBase}/${guide[1]}${guide[2] ?? ''}` };
  if (href.startsWith('#')) return { internal: false, to: href };
  if (/^https?:\/\//.test(href)) return { internal: false, to: href };
  // Paths into the repository (../design/..., ../../src/...) have no page in the app: shown as text.
  return { internal: false, to: '' };
}

function inline(text: string, helpBase: string): ReactNode[] {
  const out: ReactNode[] = [];
  const re = /`([^`]+)`|\*\*([^*]+)\*\*|\[([^\]]+)\]\(([^)\s]+)\)/g;
  let last = 0;
  let k = 0;
  for (const m of text.matchAll(re)) {
    if (m.index! > last) out.push(text.slice(last, m.index));
    if (m[1] !== undefined) out.push(<code key={k++} className="rounded bg-surface-2 px-1 text-[0.85em]">{m[1]}</code>);
    else if (m[2] !== undefined) out.push(<strong key={k++}>{inline(m[2], helpBase)}</strong>);
    else {
      const target = linkTarget(m[4]!, helpBase);
      const label = inline(m[3]!, helpBase);
      out.push(target.internal ? <Link key={k++} to={target.to} className="text-primary underline">{label}</Link>
        : target.to ? <a key={k++} href={target.to} className="text-primary underline" {...(target.to.startsWith('http') ? { target: '_blank', rel: 'noreferrer' } : {})}>{label}</a>
          : <span key={k++}>{label}</span>);
    }
    last = m.index! + m[0].length;
  }
  if (last < text.length) out.push(text.slice(last));
  return out;
}

const headingCls = ['', 'text-2xl font-semibold mb-3', 'text-xl font-semibold mt-6 mb-2', 'text-lg font-semibold mt-4 mb-2', 'font-semibold mt-3 mb-1'];

export function Markdown({ source, helpBase }: { source: string; helpBase: string }) {
  return (
    <div className="max-w-none text-sm leading-6 text-ink">
      {parseMarkdown(source).map((b, n) => {
        switch (b.kind) {
          case 'heading': {
            const Tag = (`h${b.level}`) as 'h1' | 'h2' | 'h3' | 'h4';
            return <Tag key={n} id={b.id} className={headingCls[b.level]}>{inline(b.text, helpBase)}</Tag>;
          }
          case 'paragraph': return <p key={n} className="my-2">{inline(b.text, helpBase)}</p>;
          case 'quote': return <blockquote key={n} className="my-2 border-l-4 border-gold bg-surface-2 px-3 py-2">{inline(b.text, helpBase)}</blockquote>;
          case 'code': return <pre key={n} className="my-2 overflow-x-auto rounded bg-surface-2 p-3 text-xs">{b.text}</pre>;
          case 'list': {
            const Tag = b.ordered ? 'ol' : 'ul';
            return (
              <Tag key={n} className={b.ordered ? 'my-2 list-decimal pl-6' : 'my-2 list-disc pl-6'}>
                {b.items.map((it, j) => <li key={j} className={it.depth ? 'ml-6 list-[circle]' : ''}>{inline(it.text, helpBase)}</li>)}
              </Tag>
            );
          }
          case 'table':
            return (
              <div key={n} className="my-3 overflow-x-auto">
                <table className="min-w-full border-collapse text-left text-sm">
                  <thead><tr>{b.header.map((c, j) => <th key={j} className="border border-line bg-surface-2 px-2 py-1 font-semibold">{inline(c, helpBase)}</th>)}</tr></thead>
                  <tbody>
                    {b.rows.map((r, j) => (
                      <tr key={j}>{r.map((c, x) => <td key={x} className="border border-line px-2 py-1 align-top">{inline(c, helpBase)}</td>)}</tr>
                    ))}
                  </tbody>
                </table>
              </div>
            );
          default: return <Fragment key={n} />;
        }
      })}
    </div>
  );
}
