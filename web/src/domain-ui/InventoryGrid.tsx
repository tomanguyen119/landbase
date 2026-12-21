import { AlertCircle } from 'lucide-react';
import { memo, useCallback, useId, useMemo, useRef, useState, type CSSProperties, type KeyboardEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { palette, semantic } from '../design-system/tokens';
import { cx } from '../design-system/utils';
import { formatArea } from '../platform/format';
import { useTheme } from '../platform/theme';
import { resolveStatusMeta, useStatusCatalog, type StatusMeta } from './propertyStatus';
import { swatchStyle } from './StatusBadge';

export type GridCellView = {
  propertyId: number; propertyCode: string; unitNo: string | null; netAreaM2: number | null; status: string; openDefectCount: number;
  propertyTypeCode?: string | null;
};
export type GridDensity = 'comfortable' | 'compact';
type Pos = { r: number; c: number };
type Floor = { floorNo: string; cells: GridCellView[] };

/** Next cell for an arrow / Home / End key in a ragged grid (rows of different lengths). Pure, tested. Returns null for other keys. */
export function nextGridPos(key: string, pos: Pos, rowLengths: number[], ctrl = false): Pos | null {
  const last = rowLengths.length - 1;
  if (last < 0) return null;
  const clampC = (r: number, c: number) => Math.max(0, Math.min(c, (rowLengths[r] ?? 1) - 1));
  // Rows without cells are skipped when moving up / down.
  const rowStep = (from: number, d: number) => {
    for (let r = from + d; r >= 0 && r <= last; r += d) if ((rowLengths[r] ?? 0) > 0) return r;
    return from;
  };
  switch (key) {
    case 'ArrowRight': return { r: pos.r, c: clampC(pos.r, pos.c + 1) };
    case 'ArrowLeft': return { r: pos.r, c: clampC(pos.r, pos.c - 1) };
    case 'ArrowDown': { const r = rowStep(pos.r, 1); return { r, c: clampC(r, pos.c) }; }
    case 'ArrowUp': { const r = rowStep(pos.r, -1); return { r, c: clampC(r, pos.c) }; }
    case 'Home': return ctrl ? { r: rowStep(-1, 1), c: 0 } : { r: pos.r, c: 0 };
    case 'End': { if (!ctrl) return { r: pos.r, c: clampC(pos.r, Number.MAX_SAFE_INTEGER) }; const r = rowStep(last + 1, -1); return { r, c: clampC(r, Number.MAX_SAFE_INTEGER) }; }
    default: return null;
  }
}

/**
 * Cell look of a status (ui-polish 2026-12): the status swatch with a 15 % wash of its border hue over the pale background, so the status reads at
 * a glance across a whole tower. In dark mode the deep swatch backgrounds turn a tower into a wall of colour, so the cell sits on the card surface
 * with a quieter 12 % wash and a hairline border, and the coloured label and left accent carry the status. The label still clears 4.5:1 on either
 * wash (checked against every palette token in tokens.test.ts).
 */
export const CELL_WASH = { light: 0x26, dark: 0x1f } as const;
export function cellStyle(meta: StatusMeta, mode: 'light' | 'dark'): CSSProperties {
  const base = swatchStyle(meta, mode);
  const s = palette[meta.token][mode];
  const a = CELL_WASH[mode].toString(16);
  const wash = `linear-gradient(${s.border}${a}, ${s.border}${a})`;
  return {
    ...base,
    ...(mode === 'dark' ? { backgroundColor: semantic.surface!.dark } : {}),
    backgroundImage: base.backgroundImage ? `${base.backgroundImage}, ${wash}` : wash,
    borderColor: mode === 'dark' ? `${s.border}66` : `${s.border}99`,
    borderLeftColor: s.border,
  };
}

export type GridBlock = { key: string; code: string; floors: Floor[]; count: number };

/** A floor number that means "no floor" (low-rise lots, villas): the block is drawn as a wrapping set of cells, not as floor rows. */
const noFloor = (f: string) => !f || f === '-' || f === '—';

/**
 * Groups the grid by block (tower / zone): the block is the property code without its unit suffix ("SRR-S1-1401" → "SRR-S1", shown as "S1").
 * Used when several blocks share unit numbers ("Tất cả phân khu"), so a cell code is never ambiguous. Floors keep the server order.
 */
export function groupByBlock(floors: Floor[]): GridBlock[] {
  const blocks = new Map<string, GridBlock>();
  for (const f of floors)
    for (const c of f.cells) {
      const parts = c.propertyCode.split('-');
      const key = parts.length >= 3 ? parts.slice(0, -1).join('-') : '';
      const b = blocks.get(key) ?? { key, code: parts.length >= 3 ? parts[parts.length - 2]! : '', floors: [], count: 0 };
      blocks.set(key, b);
      let fl = b.floors.find((x) => x.floorNo === f.floorNo);
      if (!fl) { fl = { floorNo: f.floorNo, cells: [] }; b.floors.push(fl); }
      fl.cells.push(c);
      b.count++;
    }
  return [...blocks.values()];
}

type CellProps = {
  cell: GridCellView; meta: StatusMeta; mode: 'light' | 'dark'; r: number; c: number; selected: boolean; tabbable: boolean; dim: boolean;
  compact: boolean; label: string; typeName?: (code: string) => string; onSelect: (id: number) => void; onFocusCell: (r: number, c: number) => void;
};

/** One unit: colour from the palette token of its status, icon + short code (never colour alone); full label in the accessible name. */
const Cell = memo(function Cell({ cell: c, meta, mode, r, c: col, selected, tabbable, dim, compact, label, typeName, onSelect, onFocusCell }: CellProps) {
  const Icon = meta.icon;
  return (
    <button
      type="button"
      data-r={r}
      data-c={col}
      tabIndex={tabbable ? 0 : -1}
      onClick={() => onSelect(c.propertyId)}
      onFocus={() => onFocusCell(r, col)}
      aria-label={label}
      aria-pressed={selected}
      title={c.propertyCode}
      data-dim={dim || undefined}
      className={cx(
        'group relative flex flex-col justify-between rounded-md border border-l-[3px] text-left',
        'transition-[transform,box-shadow,opacity,filter] duration-fast ease-standard motion-safe:hover:-translate-y-px hover:shadow-card hover:brightness-[1.03]',
        'focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus',
        compact ? 'h-10 w-16 px-1.5 py-1 text-footnote' : 'h-14 w-[4.75rem] px-1.5 py-1.5 sm:h-[3.75rem] sm:w-[5.5rem] sm:px-2',
        selected && 'shadow-popover ring-2 ring-focus ring-offset-2 ring-offset-surface',
        dim && 'opacity-30 hover:opacity-70',
      )}
      style={cellStyle(meta, mode)}
    >
      <span className="flex w-full items-center justify-between gap-1 leading-none">
        <span className={cx('num truncate font-semibold tracking-tight', !compact && 'text-[13px]')}>{c.unitNo ?? c.propertyCode}</span>
        <span className="inline-flex shrink-0 items-center gap-0.5 text-[10px] font-semibold">
          {c.openDefectCount > 0 && <AlertCircle className="h-3 w-3" aria-hidden />}
          <Icon className="h-3 w-3" aria-hidden />
          {!compact && <span className="hidden sm:inline">{meta.short}</span>}
        </span>
      </span>
      {/* every tile keeps two lines: the net area, else the unit type (lots without an area on record), else a neutral bar – never a dash */}
      {compact ? <span className="truncate leading-4">{meta.short}</span>
        : c.netAreaM2 !== null && c.netAreaM2 !== undefined
          ? <span className="num text-[11px] leading-none opacity-80">{formatArea(c.netAreaM2)}</span>
          : c.propertyTypeCode && typeName
            ? <span className="w-full truncate text-[11px] leading-none opacity-70">{typeName(c.propertyTypeCode)}</span>
            : <span aria-hidden className="mb-0.5 h-1 w-7 rounded-full bg-current opacity-20" />}
    </button>
  );
});

/**
 * Floor grid – bảng hàng (08 §6.2): one row per floor (highest first, as the server sends them), one cell per unit, coloured by the chosen
 * lens. Arrow keys move between units (one Tab stop for the whole grid), Home / End to the row ends, Ctrl+Home / Ctrl+End to the corners,
 * Enter / Space open the unit. `isMatch` dims the units a filter excludes (the grid keeps its shape so floors stay readable).
 * Several blocks ⇒ one card per block with its name (`blockNames`: block code → subdivision name) and unit count; low-rise blocks without floors
 * wrap their cells (ui-polish 2026-12). `typeName` labels units without an area by their type.
 */
export function InventoryGrid({
  floors, dimension, onSelect, selectedId, density = 'comfortable', isMatch, blockNames, typeName,
}: {
  floors: Floor[]; dimension: string; onSelect: (id: number) => void; selectedId?: number | null;
  density?: GridDensity; isMatch?: (cell: GridCellView) => boolean; blockNames?: Record<string, string>; typeName?: (code: string) => string;
}) {
  const { t } = useTranslation();
  const { data: catalog } = useStatusCatalog();
  const mode = useTheme((s) => s.mode);
  const root = useRef<HTMLDivElement>(null);
  const helpId = useId();
  const [active, setActive] = useState<Pos | null>(null);

  // One resolved meta per status code (thousands of cells share a handful of statuses).
  const metaOf = useMemo(() => {
    const cache = new Map<string, StatusMeta>();
    return (code: string) => {
      let m = cache.get(code);
      if (!m) cache.set(code, (m = resolveStatusMeta(catalog, dimension, code)));
      return m;
    };
  }, [catalog, dimension]);

  // Sections (one per block when several blocks share the grid) and the keyboard rows in render order: a floor row is a row; a block without
  // floors (low-rise) wraps all its cells as one row.
  const blocks = useMemo(() => groupByBlock(floors), [floors]);
  const grouped = blocks.length > 1;
  const sections = useMemo(() => {
    let r = 0;
    return (grouped ? blocks : [{ key: '', code: '', floors, count: 0 }]).map((b) => {
      const flat = b.floors.every((f) => noFloor(f.floorNo));
      const rows = flat ? [{ floorNo: '', cells: b.floors.flatMap((f) => f.cells) }] : b.floors;
      return { block: b, flat, rows: rows.map((f) => ({ ...f, r: r++ })) };
    });
  }, [blocks, grouped, floors]);
  const allRows = useMemo(() => sections.flatMap((s) => s.rows), [sections]);
  const rowLengths = useMemo(() => allRows.map((f) => f.cells.length), [allRows]);
  const selectedPos = useMemo(() => {
    for (const row of allRows) {
      const c = row.cells.findIndex((x) => x.propertyId === selectedId);
      if (c >= 0) return { r: row.r, c };
    }
    return null;
  }, [allRows, selectedId]);
  const firstRow = rowLengths.findIndex((n) => n > 0);
  const valid = (p: Pos | null) => !!p && p.r < rowLengths.length && p.c < (rowLengths[p.r] ?? 0);
  const tabStop = valid(active) ? active! : selectedPos ?? (firstRow >= 0 ? { r: firstRow, c: 0 } : null);

  const onFocusCell = useCallback((r: number, c: number) => setActive((p) => (p && p.r === r && p.c === c ? p : { r, c })), []);
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const el = e.target as HTMLElement;
    if (el.dataset.r === undefined) return;
    const next = nextGridPos(e.key, { r: Number(el.dataset.r), c: Number(el.dataset.c) }, rowLengths, e.ctrlKey || e.metaKey);
    if (!next) return;
    e.preventDefault();
    setActive(next);
    root.current?.querySelector<HTMLButtonElement>(`button[data-r="${next.r}"][data-c="${next.c}"]`)?.focus();
  };

  const compact = density === 'compact';
  const cellOf = (c: GridCellView, r: number, col: number) => {
    const meta = metaOf(c.status);
    const dim = isMatch ? !isMatch(c) : false;
    const label = `${c.propertyCode} – ${meta.label}${dim ? ` (${t('property.notMatching')})` : ''}`;
    return (
      <Cell key={c.propertyId} cell={c} meta={meta} mode={mode} r={r} c={col} selected={selectedId === c.propertyId}
        tabbable={!!tabStop && tabStop.r === r && tabStop.c === col} dim={dim} compact={compact} label={label} typeName={typeName}
        onSelect={onSelect} onFocusCell={onFocusCell} />
    );
  };
  const body = (s: (typeof sections)[number], caption: string) => s.flat ? (
    <ul aria-label={caption} className="flex flex-wrap gap-1.5 p-1.5">
      {s.rows[0]!.cells.map((c, col) => <li key={c.propertyId}>{cellOf(c, s.rows[0]!.r, col)}</li>)}
    </ul>
  ) : (
    <table className="border-separate border-spacing-1.5">
      <caption className="sr-only">
        {caption}
        {s === sections[0] && <span id={helpId}> – {t('property.gridKeyboardHelp')}</span>}
      </caption>
      <tbody>
        {s.rows.map((f) => (
          <tr key={f.floorNo} className="hover:bg-transparent">
            <th scope="row" className="num sticky left-0 z-[1] whitespace-nowrap bg-surface py-0 pl-1 pr-1.5 text-right align-middle text-[11px] font-medium uppercase tracking-wide text-ink-subtle sm:pr-3">
              {noFloor(f.floorNo) ? '—' : <><span className="sr-only sm:not-sr-only">{t('property.floor')} </span><span className="text-xs font-semibold normal-case text-ink-muted">{f.floorNo}</span></>}
            </th>
            {f.cells.map((c, col) => <td key={c.propertyId} className="p-0">{cellOf(c, f.r, col)}</td>)}
          </tr>
        ))}
      </tbody>
    </table>
  );
  // phones: the right edge fades while the row scrolls sideways
  const scroller = 'scrollbar-thin overflow-x-auto [mask-image:linear-gradient(to_right,#000_calc(100%-1.5rem),transparent)] sm:[mask-image:none]';

  if (!grouped) return (
    <div ref={root} onKeyDown={onKeyDown} aria-describedby={helpId}
      className="w-fit max-w-full overflow-hidden rounded-lg border border-line bg-surface p-2 shadow-card">
      <div className={scroller}>{body(sections[0]!, t('property.inventory'))}</div>
    </div>
  );
  return (
    <div ref={root} onKeyDown={onKeyDown} className="flex flex-col items-start gap-4">
      {sections.map((s) => {
        const b = s.block;
        const name = blockNames?.[b.code];
        const caption = `${t('property.block')} ${b.code}${name ? ` – ${name}` : ''}`;
        return (
          <section key={b.key} aria-label={caption} className="max-w-full overflow-hidden rounded-lg border border-line bg-surface shadow-card">
            <header className="flex items-center justify-between gap-3 border-b border-line bg-surface-2/60 px-4 py-2.5">
              <h3 className="flex min-w-0 items-center gap-2 text-sm font-semibold text-ink">
                <span className="rounded-md bg-primary px-1.5 py-0.5 text-xs font-semibold tracking-wide text-on-primary">{b.code || '—'}</span>
                <span className="truncate">{name ?? t('property.block')}</span>
              </h3>
              <span className="shrink-0 text-xs text-ink-muted">{t('property.total', { count: b.count })}</span>
            </header>
            <div className={cx(scroller, 'p-2')}>{body(s, caption)}</div>
          </section>
        );
      })}
    </div>
  );
}
