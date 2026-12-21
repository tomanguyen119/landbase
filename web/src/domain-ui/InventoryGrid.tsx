import { AlertCircle } from 'lucide-react';
import { memo, useCallback, useId, useMemo, useRef, useState, type CSSProperties, type KeyboardEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { palette, semantic } from '../design-system/tokens';
import { cx, focusRing } from '../design-system/utils';
import { formatArea, formatNumber } from '../platform/format';
import { useTheme } from '../platform/theme';
import { resolveStatusMeta, useStatusCatalog, type StatusMeta } from './propertyStatus';
import { swatchStyle } from './StatusBadge';

export type GridCellView = {
  propertyId: number; propertyCode: string; unitNo: string | null; netAreaM2: number | null; status: string; openDefectCount: number;
  propertyTypeCode?: string | null;
  /** V180 grid (additive): building, rooms, door direction, view and price before VAT (null when none or not visible to the user). */
  subdivisionId?: number; bedrooms?: number | null; bathrooms?: number | null; direction?: string | null; viewDescription?: string | null;
  priceExVat?: number | null;
  /** Every status dimension of the unit (already in the grid response), keyed in lower case (sales, payment, …). */
  statuses?: Record<string, string>;
};
/** comfortable / compact: fixed-size tiles; overview: tiles shrink to fit the width of the screen (unit number and colour only). */
export type GridDensity = 'comfortable' | 'compact' | 'overview';
export type LayoutWing = { code: string; name: string; fromUnit: string; toUnit: string; note?: string | null };
export type FloorLayout = { v: number; corridorLabel: string; wings: LayoutWing[] };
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

/** Short price for a tile: "3,25 tỷ", "850 tr" (the full amount is in the quick view and the accessible name). */
export function formatPriceShort(v: number | null | undefined): string {
  if (v === null || v === undefined) return '';
  if (v >= 1e9) return `${(v / 1e9).toLocaleString('vi-VN', { maximumFractionDigits: 2 })} tỷ`;
  if (v >= 1e6) return `${Math.round(v / 1e6).toLocaleString('vi-VN')} tr`;
  return formatNumber(v);
}

/** Unit numbers compare as numbers when both are digits ("9" < "10"), else ordinally – same rule as the server (SubdivisionLayouts). */
export function compareUnit(a: string, b: string): number {
  if (/^\d{1,15}$/.test(a) && /^\d{1,15}$/.test(b)) return Number(a) - Number(b);
  return a < b ? -1 : a > b ? 1 : 0;
}

/** The wing of a unit (by its unit number), or null when no wing's range contains it. */
export function wingOf(unitNo: string | null | undefined, layout: FloorLayout): LayoutWing | null {
  if (!unitNo) return null;
  return layout.wings.find((w) => compareUnit(w.fromUnit, unitNo) <= 0 && compareUnit(unitNo, w.toUnit) <= 0) ?? null;
}

export const OTHER_WING = '__other';

/** Splits each floor's units into the layout's wings (in layout order) plus "other"; returns the wings actually used and the cells per wing. */
export function splitWings(floors: Floor[], layout: FloorLayout) {
  const wings: (LayoutWing & { other?: boolean })[] = [...layout.wings];
  let hasOther = false;
  const rows = floors.map((f) => {
    const byWing = new Map<string, GridCellView[]>(wings.map((w) => [w.code, []]));
    byWing.set(OTHER_WING, []);
    for (const c of f.cells) {
      const w = wingOf(c.unitNo, layout);
      if (!w) hasOther = true;
      byWing.get(w ? w.code : OTHER_WING)!.push(c);
    }
    return { floorNo: f.floorNo, byWing };
  });
  if (hasOther) wings.push({ code: OTHER_WING, name: '', fromUnit: '', toUnit: '', other: true });
  const width = new Map(wings.map((w) => [w.code, Math.max(0, ...rows.map((r) => r.byWing.get(w.code)!.length))]));
  return { wings, rows, width };
}

type CellProps = {
  cell: GridCellView; meta: StatusMeta; mode: 'light' | 'dark'; r: number; c: number; selected: boolean; tabbable: boolean; dim: boolean;
  density: GridDensity; label: string; typeName?: (code: string) => string; onSelect: (id: number) => void; onFocusCell: (r: number, c: number) => void;
};

const rooms = (c: GridCellView) =>
  c.bedrooms === null || c.bedrooms === undefined ? '' : `${c.bedrooms}PN${c.bathrooms !== null && c.bathrooms !== undefined ? `·${c.bathrooms}WC` : ''}`;

/**
 * One unit: colour from the palette token of its status, icon + short code (never colour alone); full label in the accessible name.
 * Comfortable: unit · status, then area and bedrooms·bathrooms, then the price before VAT. Compact: unit · icon, then the price (else the rooms).
 * Overview: the unit number only.
 */
const Cell = memo(function Cell({ cell: c, meta, mode, r, c: col, selected, tabbable, dim, density, label, typeName, onSelect, onFocusCell }: CellProps) {
  const Icon = meta.icon;
  const compact = density === 'compact';
  const overview = density === 'overview';
  const price = formatPriceShort(c.priceExVat);
  const rm = rooms(c);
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
      title={label}
      data-dim={dim || undefined}
      className={cx(
        'group relative flex flex-col justify-between rounded-md border border-l-[3px] text-left',
        'transition-[transform,box-shadow,opacity,filter] duration-fast ease-standard motion-safe:hover:-translate-y-px hover:shadow-card hover:brightness-[1.03]',
        'focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus',
        overview ? 'h-[var(--lb-row,1.75rem)] w-full min-w-[2.25rem] justify-center px-1 text-[10.5px]'
          : compact ? 'h-11 w-[4.75rem] px-1 py-1 text-footnote' : 'h-[4.25rem] w-[6.25rem] px-1.5 py-1',
        selected && 'shadow-popover ring-2 ring-focus ring-offset-2 ring-offset-surface',
        dim && 'opacity-30 hover:opacity-70',
      )}
      style={cellStyle(meta, mode)}
    >
      {overview ? <span className="num truncate text-center font-semibold leading-none">{c.unitNo ?? c.propertyCode}</span> : (
        <>
          {compact ? (
            <>
              <span className="flex w-full items-center justify-between gap-1 leading-none">
                <span className="num truncate font-semibold tracking-tight">{c.unitNo ?? c.propertyCode}</span>
                {c.bedrooms !== null && c.bedrooms !== undefined && <span className="num shrink-0 text-[10px] opacity-80">{c.bedrooms}PN</span>}
                <span className="inline-flex shrink-0 items-center gap-0.5">
                  {c.openDefectCount > 0 && <AlertCircle className="h-3 w-3" aria-hidden />}
                  <Icon className="h-3 w-3" aria-hidden />
                </span>
              </span>
              <span className="num truncate text-[10.5px] leading-4">{price || rm || meta.short}</span>
            </>
          ) : (
            <>
              {/* unit · rooms / area (else the unit type; never a dash) / price · status */}
              <span className="flex w-full items-baseline justify-between gap-1 leading-none">
                <span className="num truncate text-[13px] font-semibold tracking-tight">{c.unitNo ?? c.propertyCode}</span>
                {rm && <span className="num shrink-0 text-[10px] font-medium opacity-80">{rm}</span>}
              </span>
              {c.netAreaM2 !== null && c.netAreaM2 !== undefined
                ? <span className="num truncate text-[10.5px] leading-none opacity-80">{formatArea(c.netAreaM2)}</span>
                : c.propertyTypeCode && typeName ? <span className="truncate text-[10.5px] leading-none opacity-70">{typeName(c.propertyTypeCode)}</span>
                  : <span aria-hidden className="h-1 w-7 rounded-full bg-current opacity-20" />}
              <span className="flex w-full items-center justify-between gap-1 leading-none">
                <span className="num truncate text-[11.5px] font-semibold">{price}</span>
                <span className="inline-flex shrink-0 items-center gap-0.5 text-[10px] font-semibold">
                  {c.openDefectCount > 0 && <AlertCircle className="h-3 w-3" aria-hidden />}
                  <Icon className="h-3 w-3" aria-hidden />
                  <span>{meta.short}</span>
                </span>
              </span>
            </>
          )}
        </>
      )}
    </button>
  );
});

/**
 * Floor grid – bảng hàng (08 §6.2): one row per floor (highest first, as the server sends them), one cell per unit, coloured by the chosen
 * lens. Arrow keys move between units (one Tab stop for the whole grid), Home / End to the row ends, Ctrl+Home / Ctrl+End to the corners,
 * Enter / Space open the unit. `isMatch` dims the units a filter excludes (the grid keeps its shape so floors stay readable).
 * Several blocks ⇒ one card per block with its name (`blockNames`: block code → subdivision name) and unit count; low-rise blocks without floors
 * wrap their cells (ui-polish 2026-12). `typeName` labels units without an area by their type.
 * V180: a building with a floor layout (`layouts`: subdivision id → layout) is drawn wing by wing on each floor, with a corridor between the
 * wings and the wing names (unit range, note) above them; the arrow keys cross the corridor. The grid sits in a frame of the screen's height
 * (`maxHeight`) with the floor numbers and wing names kept in view while it scrolls.
 */
export function InventoryGrid({
  floors, dimension, onSelect, selectedId, density = 'comfortable', isMatch, blockNames, typeName, layouts, maxHeight, onFloorClick, gapAfter,
}: {
  floors: Floor[]; dimension: string; onSelect: (id: number) => void; selectedId?: number | null;
  density?: GridDensity; isMatch?: (cell: GridCellView) => boolean; blockNames?: Record<string, string>; typeName?: (code: string) => string;
  layouts?: Record<string, FloorLayout>; maxHeight?: string;
  /** Floor label becomes a button (e.g. open that floor's plan). */
  onFloorClick?: (floorNo: string) => void;
  /** Collapsed floors: a "show N more floors" row drawn after this floor (the caller passes only the floors it shows). */
  gapAfter?: { floorNo: string; label: string; onExpand: () => void };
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

  // Sections (one per block when several blocks share the grid) and the keyboard rows in render order: a floor row is a row (its cells in wing
  // order when the building has a layout); a block without floors (low-rise) wraps all its cells as one row.
  const blocks = useMemo(() => groupByBlock(floors), [floors]);
  const grouped = blocks.length > 1;
  const sections = useMemo(() => {
    let r = 0;
    return (grouped ? blocks : [{ key: '', code: '', floors, count: 0 }]).map((b) => {
      const flat = b.floors.every((f) => noFloor(f.floorNo));
      const subIds = new Set(b.floors.flatMap((f) => f.cells.map((c) => c.subdivisionId)));
      const only = subIds.size === 1 ? [...subIds][0] : undefined;
      const layout = !flat && only !== undefined ? layouts?.[String(only)] : undefined;
      const split = layout ? splitWings(b.floors, layout) : null;
      // Stacked (comfortable / compact): each wing is its own keyboard row under the floor, so ↓ walks Dãy A → Dãy B → next floor.
      const stacked = !!split && density !== 'overview';
      const base: { floorNo: string; wing?: string; cells: GridCellView[] }[] = flat ? [{ floorNo: '', cells: b.floors.flatMap((f) => f.cells) }]
        : split ? split.rows.flatMap((x) => stacked
          ? split.wings.filter((w) => !w.other || x.byWing.get(w.code)!.length > 0).map((w) => ({ floorNo: x.floorNo, wing: w.code, cells: x.byWing.get(w.code)! }))
          : [{ floorNo: x.floorNo, cells: split.wings.flatMap((w) => x.byWing.get(w.code)!) }]) : b.floors;
      return { block: b, flat, layout, split, stacked, rows: base.map((f) => ({ ...f, r: r++ })) };
    });
  }, [blocks, grouped, floors, layouts, density]);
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

  const overview = density === 'overview';
  const cellOf = (c: GridCellView, r: number, col: number) => {
    const meta = metaOf(c.status);
    const dim = isMatch ? !isMatch(c) : false;
    const facts = [
      c.netAreaM2 !== null && c.netAreaM2 !== undefined ? formatArea(c.netAreaM2) : '',
      c.bedrooms !== null && c.bedrooms !== undefined ? t('property.cellBedrooms', { count: c.bedrooms }) : '',
      c.bathrooms !== null && c.bathrooms !== undefined ? t('property.cellBathrooms', { count: c.bathrooms }) : '',
      c.direction ? t(`property.directions.${c.direction}`, { defaultValue: c.direction }) : '',
      c.priceExVat !== null && c.priceExVat !== undefined ? t('property.cellPrice', { price: formatPriceShort(c.priceExVat) }) : '',
    ].filter(Boolean).join(', ');
    const label = `${c.propertyCode} – ${meta.label}${facts ? `, ${facts}` : ''}${dim ? ` (${t('property.notMatching')})` : ''}`;
    return (
      <Cell key={c.propertyId} cell={c} meta={meta} mode={mode} r={r} c={col} selected={selectedId === c.propertyId}
        tabbable={!!tabStop && tabStop.r === r && tabStop.c === col} dim={dim} density={density} label={label} typeName={typeName}
        onSelect={onSelect} onFocusCell={onFocusCell} />
    );
  };
  const floorHead = (floorNo: string, extra?: string, rowSpan?: number) => (
    <th scope="row" rowSpan={rowSpan} className={cx('num sticky left-0 z-[2] whitespace-nowrap bg-surface py-0 pl-1 pr-1.5 text-right align-middle text-[11px] font-medium uppercase leading-none tracking-wide text-ink-subtle sm:pr-2.5',
      !!rowSpan && 'border-r-2 border-line-strong/70', extra)}>
      {noFloor(floorNo) ? '—' : onFloorClick ? (
        <button type="button" onClick={() => onFloorClick(floorNo)} title={t('property.openFloor', { floor: floorNo })}
          className={cx('text-xs font-semibold normal-case hover:bg-primary-soft hover:text-primary', focusRing,
            rowSpan ? 'inline-flex min-w-7 justify-center rounded-md bg-surface-2 px-1 py-1 text-ink' : 'rounded px-0.5 text-ink-muted')}>
          <span className="sr-only">{t('property.floor')} </span>{floorNo}
        </button>
      ) : <><span className="sr-only">{t('property.floor')} </span>
        <span className={cx('text-xs font-semibold normal-case', rowSpan ? 'inline-flex min-w-7 justify-center rounded-md bg-surface-2 px-1 py-1 text-ink' : 'text-ink-muted')}>{floorNo}</span></>}
    </th>
  );
  const gapRow = (floorNo: string, span: number) => gapAfter && gapAfter.floorNo === floorNo && (
    <tr key={`gap${floorNo}`} className="hover:bg-transparent">
      <td colSpan={span} className="px-1 py-1.5">
        <button type="button" onClick={gapAfter.onExpand}
          className={cx('flex w-full items-center justify-center gap-1 rounded-md bg-surface-2 py-1.5 text-caption font-medium text-ink-muted hover:bg-primary-soft hover:text-primary', focusRing)}>
          {gapAfter.label}
        </button>
      </td>
    </tr>
  );
  // Elevation marks (architectural drawing): the roof slab above the top floor and the ground line (±0.00, hatched earth) under a ground floor.
  const showGround = (rows: { floorNo: string }[]) => {
    const last = rows[rows.length - 1]?.floorNo ?? '';
    return /^\d+$/.test(last) && Number(last) <= 1;
  };
  const roofRow = (cols: number) => (
    <tr aria-hidden className="hover:bg-transparent">
      <td className="sticky left-0 z-[2] bg-surface p-0 pr-1.5 text-right text-[9px] font-semibold uppercase tracking-[0.18em] text-ink-subtle sm:pr-2.5">{t('property.roof')}</td>
      <td colSpan={cols} className="p-0 align-bottom"><div className="h-1.5 rounded-full bg-ink-muted/55" /></td>
    </tr>
  );
  const groundRow = (cols: number) => (
    <tr aria-hidden className="hover:bg-transparent">
      <td className="num sticky left-0 z-[2] bg-surface p-0 pr-1.5 text-right align-top text-[9px] font-semibold tracking-wide text-ink-subtle sm:pr-2.5">±0.00</td>
      <td colSpan={cols} className="p-0 align-top">
        <div className="h-3 border-t-2 border-ink-muted/70 bg-[repeating-linear-gradient(45deg,transparent_0_5px,rgb(var(--line-strong)/0.7)_5px_6px)]" />
      </td>
    </tr>
  );
  const caption = (s: (typeof sections)[number], text: string) => (
    <caption className="sr-only">
      {text}
      {s === sections[0] && <span id={helpId}> – {t('property.gridKeyboardHelp')}</span>}
    </caption>
  );
  const tableCls = cx('border-separate', overview ? 'w-full table-fixed border-spacing-0.5' : 'border-spacing-1');
  const body = (s: (typeof sections)[number], text: string) => {
    if (s.flat) return (
      <ul aria-label={text} className="flex flex-wrap gap-1.5 p-1.5">
        {s.rows[0]!.cells.map((c, col) => <li key={c.propertyId}>{cellOf(c, s.rows[0]!.r, col)}</li>)}
      </ul>
    );
    if (s.stacked && s.split && s.layout) {
      const { wings, width } = s.split;
      const cols = Math.max(1, ...wings.map((w) => width.get(w.code) ?? 0));
      const hatch = 'bg-[repeating-linear-gradient(135deg,transparent_0_4px,rgb(var(--line-strong)/0.55)_4px_5px)]';
      const wingName = (w: (typeof wings)[number]) => (w.other ? t('property.wingOther') : w.name);
      const floorsOf = new Map<string, typeof s.rows>();
      for (const row of s.rows) (floorsOf.get(row.floorNo) ?? floorsOf.set(row.floorNo, []).get(row.floorNo)!).push(row);
      return (
        <>
          {/* Building head: name and size (single building), then which wing is which and the corridor between them. */}
          <div className="sticky left-0 top-0 z-[4] flex flex-wrap items-center gap-x-4 gap-y-1.5 border-b border-line bg-surface px-1 pb-2 pt-0.5 text-xs">
            {!grouped && (
              <span className="flex min-w-0 items-center gap-2">
                {blocks[0]?.code && <span className="rounded-md bg-primary px-1.5 py-0.5 text-[11px] font-semibold tracking-wide text-on-primary">{blocks[0].code}</span>}
                {blocks[0]?.code && blockNames?.[blocks[0].code] && <span className="truncate text-sm font-semibold text-ink">{blockNames[blocks[0].code]}</span>}
                <span className="num whitespace-nowrap text-ink-muted">{t('property.buildingMeta', { floors: floorsOf.size, units: s.rows.reduce((n, r) => n + r.cells.length, 0) })}</span>
              </span>
            )}
            <span className="flex flex-wrap items-center gap-2">
              {wings.map((w, i) => [
                i === 1 && (
                  <span key="corridor" className="flex items-center gap-1.5 text-ink-subtle">
                    <span aria-hidden className={cx('inline-block h-2.5 w-6 rounded-sm', hatch)} />{s.layout!.corridorLabel}
                  </span>
                ),
                <span key={w.code} className="flex min-w-0 items-baseline gap-1.5 rounded-md bg-surface-2 px-2 py-1">
                  <span className="rounded bg-primary/10 px-1 text-[11px] font-semibold text-primary">{w.other ? '·' : w.code}</span>
                  <span className="font-semibold text-ink">{wingName(w)}</span>
                  {!w.other && <span className="num text-ink-muted">{w.fromUnit}–{w.toUnit}</span>}
                  {w.note && <span className="truncate text-ink-subtle">· {w.note}</span>}
                </span>,
              ])}
            </span>
          </div>
          <table className={tableCls}>
            {caption(s, text)}
            <tbody>
              {roofRow(cols + 1)}
              {[...floorsOf.values()].flatMap((rows, fi) => {
                const span = rows.length * 2 - 1;
                return [
                  fi > 0 && (
                    <tr key={`sep${rows[0]!.floorNo}`} aria-hidden className="hover:bg-transparent">
                      <td colSpan={cols + 2} className="p-0"><div className="mx-1 h-px bg-line" /></td>
                    </tr>
                  ),
                  ...rows.flatMap((f, wi) => {
                    const w = wings.find((x) => x.code === f.wing)!;
                    return [
                      wi > 0 && (
                        <tr key={`k${f.floorNo}-${f.wing}`} aria-hidden className="hover:bg-transparent">
                          {/* corridor between the wings of this floor */}
                          <td colSpan={cols + 1} className="p-0"><div className={cx('h-2 rounded-sm', hatch)} /></td>
                        </tr>
                      ),
                      <tr key={`${f.floorNo}-${f.wing}`} className="hover:bg-transparent">
                        {wi === 0 && floorHead(f.floorNo, undefined, span)}
                        <th scope="row" title={[wingName(w), w.note].filter(Boolean).join(' · ')}
                          className="w-4 bg-surface p-0 text-center align-middle text-[10px] font-semibold text-ink-subtle sm:left-10">
                          <span className="sr-only">{wingName(w)}</span><span aria-hidden>{w.other ? '·' : w.code}</span>
                        </th>
                        {f.cells.map((c, col) => <td key={c.propertyId} className="p-0">{cellOf(c, f.r, col)}</td>)}
                        {Array.from({ length: cols - f.cells.length }, (_, k) => <td key={`p${k}`} aria-hidden className="p-0" />)}
                      </tr>,
                    ];
                  }),
                  gapRow(rows[0]!.floorNo, cols + 2),
                ];
              })}
              {showGround(s.rows) && groundRow(cols + 1)}
            </tbody>
          </table>
        </>
      );
    }
    if (s.split && s.layout) {
      const { wings, width } = s.split;
      const corridor = s.layout.corridorLabel;
      return (
        <table className={tableCls}>
          {caption(s, text)}
          <thead>
            <tr>
              <th scope="col" className={cx('sticky left-0 top-0 z-[3] bg-surface', overview && 'w-10')}><span className="sr-only">{t('property.floor')}</span></th>
              {wings.map((w, i) => {
                const n = Math.max(1, width.get(w.code) ?? 0);
                return [
                  i > 0 && (
                    <th key={`k${w.code}`} scope="col" className={cx('sticky top-0 z-[1] bg-surface px-0 align-bottom', overview ? 'w-5' : 'w-6')}>
                      <span className="sr-only">{corridor}</span>
                    </th>
                  ),
                  <th key={w.code} scope="colgroup" colSpan={n} className="sticky top-0 z-[1] bg-surface px-1 pb-1 pt-0.5 text-left align-bottom">
                    <span className="flex min-w-0 items-baseline gap-1.5 rounded-md bg-surface-2 px-2 py-1 text-xs">
                      <span className="shrink-0 font-semibold text-ink">{w.other ? t('property.wingOther') : w.name}</span>
                      {!w.other && <span className="num shrink-0 text-ink-muted">{w.fromUnit}–{w.toUnit}</span>}
                      {w.note && <span className="truncate text-ink-subtle">· {w.note}</span>}
                    </span>
                  </th>,
                ];
              })}
            </tr>
          </thead>
          <tbody>
            {s.rows.map((f, fi) => {
              let offset = 0;
              const byWing = s.split!.rows[fi]!.byWing;
              return [(
                <tr key={f.floorNo} className="hover:bg-transparent">
                  {floorHead(f.floorNo)}
                  {wings.flatMap((w, i) => {
                    const cells = byWing.get(w.code)!;
                    const start = offset;
                    offset += cells.length;
                    const pad = Math.max(0, (width.get(w.code) ?? 0) - cells.length);
                    return [
                      ...(i > 0 ? [
                        <td key={`k${w.code}`} aria-hidden className="p-0">
                          {/* corridor: a hatched strip between the wings, labelled once at the top */}
                          <div className={cx('mx-auto h-full rounded-sm bg-[repeating-linear-gradient(135deg,transparent_0_4px,rgb(var(--line-strong)/0.55)_4px_5px)]',
                            overview ? 'h-[var(--lb-row,1.75rem)] w-3' : 'min-h-11 w-4')}>
                            {fi === 0 && !overview && (
                              <span className="block pt-1 text-center text-[9px] font-medium uppercase leading-tight tracking-wide text-ink-subtle [writing-mode:vertical-rl]">{corridor}</span>
                            )}
                          </div>
                        </td>,
                      ] : []),
                      ...cells.map((c, k) => <td key={c.propertyId} className="p-0">{cellOf(c, f.r, start + k)}</td>),
                      ...Array.from({ length: pad }, (_, k) => <td key={`p${w.code}${k}`} aria-hidden className="p-0" />),
                    ];
                  })}
                </tr>
              ), gapRow(f.floorNo, 2 * wings.length + 1)];
            })}
          </tbody>
        </table>
      );
    }
    return (
      <table className={tableCls}>
        {caption(s, text)}
        {overview && <colgroup><col className="w-10" /></colgroup>}
        <tbody>
          {!overview && roofRow(Math.max(1, ...s.rows.map((f) => f.cells.length)))}
          {s.rows.map((f) => [(
            <tr key={f.floorNo} className="hover:bg-transparent">
              {floorHead(f.floorNo)}
              {f.cells.map((c, col) => <td key={c.propertyId} className="p-0">{cellOf(c, f.r, col)}</td>)}
            </tr>), gapRow(f.floorNo, Math.max(1, ...s.rows.map((x) => x.cells.length)) + 1)])}
          {!overview && showGround(s.rows) && groundRow(Math.max(1, ...s.rows.map((f) => f.cells.length)))}
        </tbody>
      </table>
    );
  };
  // The frame scrolls both ways inside the screen height; phones: the right edge fades while the row scrolls sideways.
  const scroller = cx('scrollbar-thin overflow-auto overscroll-contain [mask-image:linear-gradient(to_right,#000_calc(100%-1.5rem),transparent)] sm:[mask-image:none]');
  // Overview: the rows shrink so every floor fits the frame (14–28 px a row).
  const floorRows = sections.reduce((n, s) => n + (s.flat ? 1 : s.rows.length), 0) + (sections.some((s) => s.split) ? 1.4 : 0) + (grouped ? sections.length * 1.6 : 0);
  const frameH = maxHeight ? parseFloat(maxHeight) : NaN;
  const rowPx = overview && Number.isFinite(frameH) && floorRows > 0 ? Math.max(14, Math.min(28, Math.floor((frameH - 16) / floorRows) - 2)) : null;
  const frame = { maxHeight, ...(rowPx ? { '--lb-row': `${rowPx}px` } : {}) } as CSSProperties;

  if (!grouped) return (
    <div ref={root} onKeyDown={onKeyDown} aria-describedby={helpId}
      className={cx('max-w-full overflow-hidden rounded-lg border border-line bg-surface p-1.5 shadow-card', overview ? 'w-full' : 'w-fit')}>
      <div className={scroller} style={frame}>{body(sections[0]!, t('property.inventory'))}</div>
    </div>
  );
  return (
    <div ref={root} onKeyDown={onKeyDown} className={cx('scrollbar-thin flex flex-col items-start gap-3 overflow-auto', overview && 'items-stretch')} style={frame}>
      {sections.map((s) => {
        const b = s.block;
        const name = blockNames?.[b.code];
        const text = `${t('property.block')} ${b.code}${name ? ` – ${name}` : ''}`;
        return (
          <section key={b.key} aria-label={text} className="max-w-full shrink-0 overflow-hidden rounded-lg border border-line bg-surface shadow-card">
            <header className="flex items-center justify-between gap-3 border-b border-line bg-surface-2/60 px-3 py-1.5">
              <h3 className="flex min-w-0 items-center gap-2 text-sm font-semibold text-ink">
                <span className="rounded-md bg-primary px-1.5 py-0.5 text-xs font-semibold tracking-wide text-on-primary">{b.code || '—'}</span>
                <span className="truncate">{name ?? t('property.block')}</span>
              </h3>
              <span className="shrink-0 text-xs text-ink-muted">{t('property.total', { count: b.count })}</span>
            </header>
            <div className={cx(scroller, 'p-1.5')}>{body(s, text)}</div>
          </section>
        );
      })}
    </div>
  );
}
