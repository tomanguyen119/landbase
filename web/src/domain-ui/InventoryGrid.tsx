import { AlertCircle } from 'lucide-react';
import { memo, useCallback, useId, useMemo, useRef, useState, type KeyboardEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { cx } from '../design-system/utils';
import { formatArea } from '../platform/format';
import { useTheme } from '../platform/theme';
import { resolveStatusMeta, useStatusCatalog, type StatusMeta } from './propertyStatus';
import { swatchStyle } from './StatusBadge';

export type GridCellView = {
  propertyId: number; propertyCode: string; unitNo: string | null; netAreaM2: number | null; status: string; openDefectCount: number;
  propertyTypeCode?: string;
};
export type GridDensity = 'comfortable' | 'compact';
type Pos = { r: number; c: number };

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

type CellProps = {
  cell: GridCellView; meta: StatusMeta; mode: 'light' | 'dark'; r: number; c: number; selected: boolean; tabbable: boolean; dim: boolean;
  compact: boolean; label: string; onSelect: (id: number) => void; onFocusCell: (r: number, c: number) => void;
};

/** One unit: colour from the palette token of its status, icon + short code (never colour alone); full label in the accessible name. */
const Cell = memo(function Cell({ cell: c, meta, mode, r, c: col, selected, tabbable, dim, compact, label, onSelect, onFocusCell }: CellProps) {
  const Icon = meta.icon;
  const sw = swatchStyle(meta, mode);
  return (
    <td className="p-0">
      <button
        type="button"
        data-r={r}
        data-c={col}
        tabIndex={tabbable ? 0 : -1}
        onClick={() => onSelect(c.propertyId)}
        onFocus={() => onFocusCell(r, col)}
        aria-label={label}
        aria-pressed={selected}
        data-dim={dim || undefined}
        className={cx(
          'group relative flex flex-col justify-between rounded-md border border-l-4 text-left',
          'transition-[transform,box-shadow,opacity] duration-fast ease-standard motion-safe:hover:-translate-y-px hover:shadow-card',
          'focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus',
          compact ? 'h-10 w-16 px-1.5 py-1 text-footnote' : 'h-[4.5rem] w-28 p-2 text-caption',
          selected && 'shadow-popover ring-2 ring-focus ring-offset-2 ring-offset-surface',
          dim && 'opacity-30 hover:opacity-70',
        )}
        style={{ ...sw, borderLeftColor: sw.borderColor }}
      >
        <span className="flex w-full items-center justify-between gap-1 font-semibold leading-4">
          <span className="num truncate">{c.unitNo ?? c.propertyCode}</span>
          {c.openDefectCount > 0 && <AlertCircle className="h-3 w-3 shrink-0" aria-hidden />}
        </span>
        <span className="flex items-center gap-1 leading-4">
          <Icon className="h-3 w-3 shrink-0" aria-hidden />
          <span className="truncate">{meta.short}</span>
        </span>
        {!compact && <span className="num truncate leading-4 opacity-80">{formatArea(c.netAreaM2)}</span>}
      </button>
    </td>
  );
});

/**
 * Floor grid – bảng hàng (08 §6.2): one row per floor (highest first, as the server sends them), one cell per unit, coloured by the chosen
 * lens. Arrow keys move between units (one Tab stop for the whole grid), Home / End to the row ends, Ctrl+Home / Ctrl+End to the corners,
 * Enter / Space open the unit. `isMatch` dims the units a filter excludes (the grid keeps its shape so floors stay readable).
 */
export function InventoryGrid({
  floors, dimension, onSelect, selectedId, density = 'comfortable', isMatch,
}: {
  floors: { floorNo: string; cells: GridCellView[] }[]; dimension: string; onSelect: (id: number) => void; selectedId?: number | null;
  density?: GridDensity; isMatch?: (cell: GridCellView) => boolean;
}) {
  const { t } = useTranslation();
  const { data: catalog } = useStatusCatalog();
  const mode = useTheme((s) => s.mode);
  const table = useRef<HTMLTableElement>(null);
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

  const rowLengths = useMemo(() => floors.map((f) => f.cells.length), [floors]);
  const selectedPos = useMemo(() => {
    for (let r = 0; r < floors.length; r++) {
      const c = floors[r]!.cells.findIndex((x) => x.propertyId === selectedId);
      if (c >= 0) return { r, c };
    }
    return null;
  }, [floors, selectedId]);
  const firstRow = rowLengths.findIndex((n) => n > 0);
  const valid = (p: Pos | null) => !!p && p.r < floors.length && p.c < (rowLengths[p.r] ?? 0);
  const tabStop = valid(active) ? active! : selectedPos ?? (firstRow >= 0 ? { r: firstRow, c: 0 } : null);

  const onFocusCell = useCallback((r: number, c: number) => setActive((p) => (p && p.r === r && p.c === c ? p : { r, c })), []);
  const onKeyDown = (e: KeyboardEvent<HTMLTableElement>) => {
    const el = e.target as HTMLElement;
    if (el.dataset.r === undefined) return;
    const next = nextGridPos(e.key, { r: Number(el.dataset.r), c: Number(el.dataset.c) }, rowLengths, e.ctrlKey || e.metaKey);
    if (!next) return;
    e.preventDefault();
    setActive(next);
    table.current?.querySelector<HTMLButtonElement>(`button[data-r="${next.r}"][data-c="${next.c}"]`)?.focus();
  };

  const compact = density === 'compact';
  return (
    <div className="overflow-x-auto rounded-lg border border-line bg-surface shadow-card scrollbar-thin">
      <table ref={table} className="border-separate border-spacing-1.5" onKeyDown={onKeyDown} aria-describedby={helpId}>
        <caption className="sr-only">
          {t('property.inventory')}
          <span id={helpId}> – {t('property.gridKeyboardHelp')}</span>
        </caption>
        <tbody>
          {floors.map((f, r) => (
            <tr key={f.floorNo}>
              <th scope="row" className="sticky left-0 z-[1] whitespace-nowrap bg-surface pl-2 pr-3 text-right text-caption font-medium text-ink-muted">
                <span className="hidden sm:inline">{t('property.floor')} </span>
                <span className="num">{f.floorNo}</span>
              </th>
              {f.cells.map((c, col) => {
                const meta = metaOf(c.status);
                const dim = isMatch ? !isMatch(c) : false;
                const label = `${c.propertyCode} – ${meta.label}${dim ? ` (${t('property.notMatching')})` : ''}`;
                return (
                  <Cell key={c.propertyId} cell={c} meta={meta} mode={mode} r={r} c={col} selected={selectedId === c.propertyId}
                    tabbable={!!tabStop && tabStop.r === r && tabStop.c === col} dim={dim} compact={compact} label={label}
                    onSelect={onSelect} onFocusCell={onFocusCell} />
                );
              })}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
