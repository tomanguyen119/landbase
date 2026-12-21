import { Award } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, cx } from '../../../design-system';
import { formatPriceShort } from '../../../domain-ui/InventoryGrid';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatNumber } from '../../../platform/format';
import { grossAreaOf } from './ListView';
import { roomsLabel, type InvUnit } from './model';

/**
 * Side-by-side comparison of 2–4 units checked in the list (Bảng hàng redesign 2026-12). Pure presentation of data already loaded: the largest
 * area and the lowest price before VAT are marked subtly (only when units differ); prices only when the user may see them.
 */
export function CompareDialog({ units, onClose, pricesVisible, typeName, wingLabel, buildingLabel, dimension = 'SALES' }: {
  units: InvUnit[];
  onClose: () => void;
  pricesVisible: boolean;
  typeName: (code: string) => string;
  wingLabel: (code: string) => string;
  buildingLabel?: (subdivisionId?: number) => string;
  /** Status lens of the board (default SALES). */
  dimension?: string;
}) {
  const { t } = useTranslation();
  const dash = <span className="text-ink-subtle">—</span>;
  const text = (v: string | null | undefined): ReactNode => (v ? v : dash);
  const dirLabel = (d: string | null | undefined) => (d ? t(`property.directions.${d}`, { defaultValue: d }) : '');

  /** Ids holding the best value (max or min) when at least two units have a value and they are not all equal. */
  const best = (get: (u: InvUnit) => number | null | undefined, pick: 'max' | 'min'): Set<number> => {
    const vals = units.map((u) => get(u)).filter((v): v is number => v !== null && v !== undefined);
    if (vals.length < 2 || Math.min(...vals) === Math.max(...vals)) return new Set();
    const target = pick === 'max' ? Math.max(...vals) : Math.min(...vals);
    return new Set(units.filter((u) => get(u) === target).map((u) => u.propertyId));
  };
  const bestGross = best(grossAreaOf, 'max');
  const bestNet = best((u) => u.netAreaM2, 'max');
  const bestPrice = pricesVisible ? best((u) => u.priceExVat, 'min') : new Set<number>();

  const area = (v: number | null | undefined) => (v === null || v === undefined ? dash : formatNumber(v));
  const marked = (on: boolean, content: ReactNode, hint: string) => (
    <span className={cx('inline-flex items-center gap-1', on && 'rounded-md bg-success-soft px-1.5 py-0.5 font-semibold text-success-fg')}
      title={on ? hint : undefined}>
      {on && <Award className="h-3.5 w-3.5" aria-hidden />}
      {content}
      {on && <span className="sr-only">({hint})</span>}
    </span>
  );

  type Row = { key: string; label: string; cell: (u: InvUnit) => ReactNode; numeric?: boolean };
  const rows: Row[] = [
    ...(buildingLabel ? [{ key: 'building', label: t('property.listView.building'), cell: (u: InvUnit) => text(buildingLabel(u.subdivisionId)) }] : []),
    { key: 'floor', label: t('property.floor'), cell: (u) => u.floorNo },
    { key: 'wing', label: t('property.listView.wing'), cell: (u) => wingLabel(u.wing) },
    { key: 'type', label: t('property.listView.type'), cell: (u) => text(u.propertyTypeCode ? typeName(u.propertyTypeCode) : '') },
    { key: 'rooms', label: t('property.compare.rooms'), cell: (u) => text(roomsLabel(u)) },
    { key: 'gross', label: t('property.listView.grossArea'), numeric: true,
      cell: (u) => marked(bestGross.has(u.propertyId), area(grossAreaOf(u)), t('property.compare.bestArea')) },
    { key: 'net', label: t('property.listView.netArea'), numeric: true,
      cell: (u) => marked(bestNet.has(u.propertyId), area(u.netAreaM2), t('property.compare.bestArea')) },
    { key: 'direction', label: t('property.listView.doorDirection'), cell: (u) => text(dirLabel(u.direction)) },
    { key: 'view', label: t('property.listView.view'), cell: (u) => text(u.viewDescription) },
    ...(pricesVisible ? [{ key: 'price', label: t('property.listView.price'), numeric: true,
      cell: (u: InvUnit) => marked(bestPrice.has(u.propertyId), formatPriceShort(u.priceExVat) || dash, t('property.compare.bestPrice')) }] : []),
    { key: 'status', label: t('property.listView.status'), cell: (u) => <StatusBadge dimension={dimension} code={u.status} /> },
  ];

  return (
    <Dialog open title={t('property.compare.title')} onClose={onClose} size="wide"
      description={t('property.compare.description', { count: units.length })}
      footer={<Button variant="secondary" onClick={onClose}>{t('property.compare.close')}</Button>}>
      <div className="-mx-5 -my-5 overflow-x-auto scrollbar-thin">
        <table className="w-full min-w-[36rem] border-separate border-spacing-0 text-[13px]">
          <caption className="sr-only">{t('property.compare.title')}</caption>
          <thead>
            <tr>
              <th scope="col" className="w-44 border-b border-line bg-surface-2 px-4 py-2.5 text-left text-caption font-semibold text-ink-muted">
                {t('property.compare.criterion')}
              </th>
              {units.map((u) => (
                <th key={u.propertyId} scope="col" className="border-b border-l border-line bg-surface-2 px-4 py-2.5 text-left">
                  <span className="num text-sm font-semibold tracking-tight text-ink">{u.propertyCode}</span>
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.key} className="[&>*]:border-b [&>*]:border-line last:[&>*]:border-b-0 hover:bg-canvas">
                <th scope="row" className="whitespace-nowrap px-4 py-2 text-left font-medium text-ink-muted">{r.label}</th>
                {units.map((u) => (
                  <td key={u.propertyId} className={cx('border-l border-line px-4 py-2 align-middle text-ink', r.numeric && 'num')}>{r.cell(u)}</td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </Dialog>
  );
}
