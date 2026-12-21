import { AlertCircle } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { palette, semantic } from '../design-system/tokens';
import { formatArea } from '../platform/format';
import { useTheme } from '../platform/theme';
import { resolveStatusMeta, useStatusCatalog, type StatusMeta } from './propertyStatus';
import { swatchStyle } from './StatusBadge';

export type GridCellView = { propertyId: number; propertyCode: string; unitNo: string | null; netAreaM2: number | null; status: string; openDefectCount: number;
  propertyTypeCode?: string | null };

/**
 * Cell look of a status: the status swatch with a 15 % wash of its border hue over the pale background, so the status reads at a glance across a
 * whole tower. In dark mode the deep swatch backgrounds turn a tower into a wall of colour, so the cell sits on the card surface with a quieter
 * 12 % wash and a hairline border, and the coloured label and left accent carry the status. The label still clears 4.5:1 on either wash
 * (checked against every palette token in tokens.test.ts).
 */
export const CELL_WASH = { light: 0x26, dark: 0x1f } as const;
export function cellStyle(meta: StatusMeta, mode: 'light' | 'dark'): React.CSSProperties {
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

type Floor = { floorNo: string; cells: GridCellView[] };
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

/**
 * Floor grid (08 §6.2): one row per floor (highest first), one cell per unit, coloured by the chosen lens.
 * Each cell carries colour + icon + short code; the accessible name carries the full label. Several blocks ⇒ one card per block with its
 * name (`blockNames`: block code → subdivision name) and unit count; low-rise blocks without floors wrap their cells.
 */
export function InventoryGrid({
  floors, dimension, onSelect, selectedId, blockNames, typeName,
}: { floors: Floor[]; dimension: string; onSelect: (id: number) => void; selectedId?: number | null; blockNames?: Record<string, string>;
  typeName?: (code: string) => string }) {
  const { t } = useTranslation();
  const { data: catalog } = useStatusCatalog();
  const mode = useTheme((s) => s.mode);
  const blocks = groupByBlock(floors);
  const grouped = blocks.length > 1;

  const cell = (c: GridCellView) => {
    const meta = resolveStatusMeta(catalog, dimension, c.status);
    const Icon = meta.icon;
    const selected = selectedId === c.propertyId;
    return (
      <button
        type="button"
        onClick={() => onSelect(c.propertyId)}
        aria-label={`${c.propertyCode} – ${meta.label}`}
        aria-pressed={selected}
        title={c.propertyCode}
        className="flex h-14 w-[4.75rem] flex-col sm:h-[3.75rem] sm:w-[5.5rem] justify-between rounded-lg border border-l-[3px] px-1.5 py-1.5 text-left sm:px-2 transition-[transform,box-shadow,filter] duration-150 hover:-translate-y-px hover:shadow-md hover:brightness-[1.03] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-teal"
        style={{ ...cellStyle(meta, mode), outline: selected ? `2px solid ${palette[meta.token][mode].fg}` : undefined, outlineOffset: selected ? 1 : undefined }}
      >
        <span className="flex w-full items-center justify-between gap-1 leading-none">
          <span className="truncate text-[13px] font-semibold tracking-tight tabular-nums">{c.unitNo ?? c.propertyCode}</span>
          <span className="inline-flex shrink-0 items-center gap-0.5 text-[10px] font-semibold">
            {c.openDefectCount > 0 && <AlertCircle className="h-3 w-3" aria-hidden />}
            <Icon className="h-3 w-3" aria-hidden />
            <span className="hidden sm:inline">{meta.short}</span>
          </span>
        </span>
        {/* every tile keeps two lines: the net area, else the unit type (lots without an area on record), else a neutral bar – never a dash */}
        {c.netAreaM2 !== null && c.netAreaM2 !== undefined
          ? <span className="text-[11px] leading-none tabular-nums opacity-80">{formatArea(c.netAreaM2)}</span>
          : c.propertyTypeCode && typeName
            ? <span className="w-full truncate text-[11px] leading-none opacity-70">{typeName(c.propertyTypeCode)}</span>
            : <span aria-hidden className="mb-0.5 h-1 w-7 rounded-full bg-current opacity-20" />}
      </button>
    );
  };

  const body = (fs: Floor[], caption: string) => fs.every((f) => noFloor(f.floorNo)) ? (
    <ul aria-label={caption} className="flex flex-wrap gap-1.5 p-1.5">
      {fs.flatMap((f) => f.cells).map((c) => <li key={c.propertyId}>{cell(c)}</li>)}
    </ul>
  ) : (
    <table className="border-separate border-spacing-1.5 text-xs">
      <caption className="sr-only">{caption}</caption>
      <tbody>
        {fs.map((f) => (
          <tr key={f.floorNo} className="hover:bg-transparent">
            <th scope="row" className="sticky left-0 z-[1] whitespace-nowrap bg-surface py-0 pl-1 pr-1.5 text-right sm:pr-3 align-middle text-[11px] font-medium uppercase tracking-wide text-ink-subtle tabular-nums">
              {noFloor(f.floorNo) ? '—' : <><span className="sr-only sm:not-sr-only">{t('property.floor')} </span><span className="text-xs font-semibold normal-case text-ink-muted">{f.floorNo}</span></>}
            </th>
            {f.cells.map((c) => <td key={c.propertyId} className="p-0">{cell(c)}</td>)}
          </tr>
        ))}
      </tbody>
    </table>
  );

  if (!grouped) return (
    <div className="lb-card w-fit max-w-full overflow-hidden rounded-xl border border-line bg-surface p-2"><div className="lb-scroll overflow-x-auto [mask-image:linear-gradient(to_right,#000_calc(100%-1.5rem),transparent)] sm:[mask-image:none]">{body(floors, t('property.inventory'))}</div></div>
  );
  return (
    <div className="flex flex-col items-start gap-4">
      {blocks.map((b) => {
        const name = blockNames?.[b.code];
        const caption = `${t('property.block')} ${b.code}${name ? ` – ${name}` : ''}`;
        return (
          <section key={b.key} aria-label={caption} className="lb-card max-w-full overflow-hidden rounded-xl border border-line bg-surface">
            <header className="flex items-center justify-between gap-3 border-b border-line bg-surface-2/60 px-4 py-2.5">
              <h3 className="flex min-w-0 items-center gap-2 text-sm font-semibold text-ink">
                <span className="rounded-md bg-primary px-1.5 py-0.5 text-xs font-semibold tracking-wide text-white dark:text-navy">{b.code || '—'}</span>
                <span className="truncate">{name ?? t('property.block')}</span>
              </h3>
              <span className="shrink-0 text-xs text-ink-muted">{t('property.total', { count: b.count })}</span>
            </header>
            <div className="lb-scroll overflow-x-auto p-2 [mask-image:linear-gradient(to_right,#000_calc(100%-1.5rem),transparent)] sm:[mask-image:none]">{body(b.floors, caption)}</div>
          </section>
        );
      })}
    </div>
  );
}
