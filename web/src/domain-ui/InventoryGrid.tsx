import { AlertCircle } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { palette } from '../design-system/tokens';
import { formatArea } from '../platform/format';
import { useTheme } from '../platform/theme';
import { resolveStatusMeta, useStatusCatalog, type StatusMeta } from './propertyStatus';
import { swatchStyle } from './StatusBadge';

export type GridCellView = { propertyId: number; propertyCode: string; unitNo: string | null; netAreaM2: number | null; status: string; openDefectCount: number };

/**
 * Cell look of a status: the status swatch with a 15 % wash of its border hue over the pale background, so the status reads at a glance across a
 * whole tower (the label colour still clears 4.5:1 on the wash – checked against every palette token in tokens.test.ts).
 */
export function cellStyle(meta: StatusMeta, mode: 'light' | 'dark'): React.CSSProperties {
  const base = swatchStyle(meta, mode);
  const s = palette[meta.token][mode];
  const wash = `linear-gradient(${s.border}26, ${s.border}26)`;
  return { ...base, backgroundImage: base.backgroundImage ? `${base.backgroundImage}, ${wash}` : wash, borderColor: `${s.border}99`, borderLeftColor: s.border };
}

/**
 * Floor grid (08 §6.2): one row per floor (highest first), one cell per unit, coloured by the chosen lens.
 * Each cell carries colour + icon + short code; the accessible name carries the full label.
 */
export function InventoryGrid({
  floors, dimension, onSelect, selectedId,
}: { floors: { floorNo: string; cells: GridCellView[] }[]; dimension: string; onSelect: (id: number) => void; selectedId?: number | null }) {
  const { t } = useTranslation();
  const { data: catalog } = useStatusCatalog();
  const mode = useTheme((s) => s.mode);
  return (
    <div className="lb-card lb-scroll overflow-x-auto rounded-xl border border-line bg-surface p-2">
      <table className="border-separate border-spacing-1.5 text-xs">
        <caption className="sr-only">{t('property.inventory')}</caption>
        <tbody>
          {floors.map((f) => (
            <tr key={f.floorNo} className="hover:bg-transparent">
              <th scope="row" className="sticky left-0 z-[1] whitespace-nowrap bg-surface py-0 pl-1 pr-3 text-right align-middle text-[11px] font-medium uppercase tracking-wide text-ink-subtle tabular-nums">
                {t('property.floor')} <span className="text-xs font-semibold normal-case text-ink-muted">{f.floorNo}</span>
              </th>
              {f.cells.map((c) => {
                const meta = resolveStatusMeta(catalog, dimension, c.status);
                const Icon = meta.icon;
                const selected = selectedId === c.propertyId;
                return (
                  <td key={c.propertyId} className="p-0">
                    <button
                      type="button"
                      onClick={() => onSelect(c.propertyId)}
                      aria-label={`${c.propertyCode} – ${meta.label}`}
                      aria-pressed={selected}
                      className="flex h-[3.75rem] w-[5.5rem] flex-col justify-between rounded-lg border border-l-[3px] px-2 py-1.5 text-left transition-[transform,box-shadow,filter] duration-150 hover:-translate-y-px hover:shadow-md hover:brightness-[1.03] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-teal"
                      style={{ ...cellStyle(meta, mode), outline: selected ? `2px solid ${palette[meta.token][mode].fg}` : undefined, outlineOffset: selected ? 1 : undefined }}
                    >
                      <span className="flex w-full items-center justify-between gap-1 leading-none">
                        <span className="truncate text-[13px] font-semibold tracking-tight tabular-nums">{c.unitNo ?? c.propertyCode}</span>
                        <span className="inline-flex shrink-0 items-center gap-0.5 text-[10px] font-semibold">
                          {c.openDefectCount > 0 && <AlertCircle className="h-3 w-3" aria-hidden />}
                          <Icon className="h-3 w-3" aria-hidden />
                          {meta.short}
                        </span>
                      </span>
                      <span className="text-[11px] leading-none tabular-nums opacity-80">{formatArea(c.netAreaM2)}</span>
                    </button>
                  </td>
                );
              })}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
