import { AlertCircle } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { palette } from '../design-system/tokens';
import { formatArea } from '../platform/format';
import { useTheme } from '../platform/theme';
import { resolveStatusMeta, useStatusCatalog } from './propertyStatus';
import { swatchStyle } from './StatusBadge';

export type GridCellView = { propertyId: number; propertyCode: string; unitNo: string | null; netAreaM2: number | null; status: string; openDefectCount: number };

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
    <div className="overflow-x-auto rounded-lg border border-line bg-surface">
      <table className="border-separate border-spacing-1 text-xs">
        <caption className="sr-only">{t('property.inventory')}</caption>
        <tbody>
          {floors.map((f) => (
            <tr key={f.floorNo}>
              <th scope="row" className="sticky left-0 bg-surface px-2 text-right font-medium text-ink-muted">
                {t('property.floor')} {f.floorNo}
              </th>
              {f.cells.map((c) => {
                const meta = resolveStatusMeta(catalog, dimension, c.status);
                const Icon = meta.icon;
                const selected = selectedId === c.propertyId;
                return (
                  <td key={c.propertyId}>
                    <button
                      type="button"
                      onClick={() => onSelect(c.propertyId)}
                      aria-label={`${c.propertyCode} – ${meta.label}`}
                      aria-pressed={selected}
                      className="flex h-16 w-24 flex-col items-start justify-between rounded border-l-4 border p-1.5 text-left focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary"
                      style={{ ...swatchStyle(meta, mode), borderLeftColor: palette[meta.token][mode].border, outline: selected ? `2px solid ${palette[meta.token][mode].fg}` : undefined }}
                    >
                      <span className="flex w-full items-center justify-between gap-1 font-semibold">
                        <span className="truncate">{c.unitNo ?? c.propertyCode}</span>
                        {c.openDefectCount > 0 && <AlertCircle className="h-3 w-3 shrink-0" aria-hidden />}
                      </span>
                      <span className="flex items-center gap-1">
                        <Icon className="h-3 w-3" aria-hidden />
                        {meta.short}
                      </span>
                      <span className="opacity-80">{formatArea(c.netAreaM2)}</span>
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
