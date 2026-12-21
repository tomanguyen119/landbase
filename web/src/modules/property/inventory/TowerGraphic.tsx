import { useTranslation } from 'react-i18next';
import { cx } from '../../../design-system/utils';

/**
 * Schematic elevation of the building (ui 2026-12): one band per floor, top floor first, with a roof cap and the ground line – a drawing from
 * the floor list, not a photo. The current floor is highlighted; with `onPick` each floor band is a button (Sơ đồ tầng).
 */
export function TowerGraphic({ floors, current, onPick, className }: {
  floors: string[]; current?: string | null; onPick?: (floorNo: string) => void; className?: string;
}) {
  const { t } = useTranslation();
  const n = Math.max(1, floors.length);
  const W = 120, top = 14, base = 12, H = Math.min(300, Math.max(140, n * 8)) ;
  const band = (H - top - base) / n;
  return (
    <svg viewBox={`0 0 ${W} ${H}`} role={onPick ? 'group' : 'img'} aria-label={t('property.tower.label', { count: floors.length })}
      className={cx('h-auto w-full max-w-[9rem] select-none', className)}>
      {/* roof cap and parapet */}
      <rect x={30} y={2} width={60} height={6} rx={1.5} className="fill-ink-muted/50" />
      <rect x={22} y={8} width={76} height={top - 8} rx={1} className="fill-ink-muted/70" />
      {floors.map((f, i) => {
        const y = top + i * band;
        const on = current === f;
        const body = (
          <g key={f}>
            <rect x={24} y={y} width={72} height={band} className={cx(on ? 'fill-primary' : 'fill-primary-soft', 'stroke-surface')} strokeWidth={Math.min(1, band / 5)} />
            {band >= 5 && Array.from({ length: 6 }, (_, k) => (
              <rect key={k} x={28 + k * 11.2} y={y + band * 0.25} width={7} height={band * 0.5} rx={0.6}
                className={on ? 'fill-on-primary/80' : 'fill-primary/25'} />
            ))}
          </g>
        );
        return onPick ? (
          <a key={f} role="button" tabIndex={-1} aria-label={`${t('property.floor')} ${f}`} onClick={() => onPick(f)} className="cursor-pointer">{body}</a>
        ) : body;
      })}
      {/* ground line ±0.00 and earth */}
      <rect x={6} y={H - base} width={W - 12} height={2} className="fill-ink-muted/70" />
      {Array.from({ length: 12 }, (_, k) => (
        <line key={k} x1={8 + k * 9} y1={H - base + 3} x2={2 + k * 9} y2={H - 1} className="stroke-line-strong" strokeWidth={1} />
      ))}
    </svg>
  );
}
