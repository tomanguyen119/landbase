import { formatFull, type Unit } from './format';

export type TableColumn = { key: string; label: string; numeric?: boolean; unit?: Unit; format?: (v: unknown) => string };

/** Table widget (and the table view of every chart): sticky header, numbers right-aligned in tabular figures, scrolls inside its cell. */
export function TableWidget({ columns, rows, caption }: { columns: TableColumn[]; rows: unknown[][]; caption?: string }) {
  const cell = (c: TableColumn, v: unknown) => {
    if (v === null || v === undefined) return '—';
    if (c.format) return c.format(v);
    if (c.numeric && typeof v === 'number') return formatFull(v, c.unit ?? 'NUMBER');
    return String(v);
  };
  return (
    <div className="h-full overflow-auto">
      <table className="w-full text-sm">
        {caption && <caption className="sr-only">{caption}</caption>}
        <thead className="sticky top-0 bg-surface">
          <tr className="border-b border-line text-left text-caption text-ink-muted">
            {columns.map((c) => <th key={c.key} scope="col" className={`px-2 py-1.5 font-medium ${c.numeric ? 'text-right' : ''}`}>{c.label}</th>)}
          </tr>
        </thead>
        <tbody>
          {rows.map((r, i) => (
            <tr key={i} className="border-b border-line/60 last:border-0 hover:bg-surface-2/60">
              {columns.map((c, j) => (
                <td key={c.key} className={`px-2 py-1.5 ${c.numeric ? 'num text-right' : ''}`}>{cell(c, r[j])}</td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
