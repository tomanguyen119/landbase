import { ArrowDownRight, ArrowUpRight, Minus } from 'lucide-react';
import { deltaPct, formatCompact, formatFull, formatPct, type Unit } from './format';

type Props = {
  value: number | null; unit: Unit; previous?: number | null; goodWhen?: 'UP' | 'DOWN'; trend?: (number | null)[];
  periodLabel?: string; previousLabel?: string;
};

/** Sparkline: the de-emphasis hue for the history, the accent (slot 1) for the current period. No axes; the card carries the numbers. */
export function Sparkline({ values, width = 120, height = 32 }: { values: (number | null)[]; width?: number; height?: number }) {
  const nums = values.filter((v): v is number => v !== null);
  if (nums.length < 2) return null;
  const lo = Math.min(...nums), hi = Math.max(...nums);
  const x = (i: number) => 2 + ((width - 6) * i) / (values.length - 1);
  const y = (v: number) => (hi === lo ? height / 2 : 3 + ((height - 6) * (hi - v)) / (hi - lo));
  let d = '', pen = false;
  values.forEach((v, i) => {
    if (v === null) { pen = false; return; }
    d += `${pen ? 'L' : 'M'}${x(i).toFixed(1)},${y(v).toFixed(1)}`;
    pen = true;
  });
  const li = values.length - 1, lv = values[li];
  return (
    <svg width={width} height={height} aria-hidden className="block overflow-visible">
      <path d={d} fill="none" strokeWidth={2} strokeLinejoin="round" strokeLinecap="round" style={{ stroke: 'var(--chart-muted)' }} />
      {lv !== null && lv !== undefined && (
        <circle cx={x(li)} cy={y(lv)} r={4} strokeWidth={2} style={{ fill: 'var(--chart-1)', stroke: 'var(--chart-surface)' }} />
      )}
    </svg>
  );
}

/**
 * Stat tile: value (compact: tỷ / triệu, full value in the title), signed delta vs the named previous period – colour = direction × whether up
 * is good, always with an arrow icon and the text, never colour alone – and an optional sparkline.
 */
export function KpiCard({ value, unit, previous = null, goodWhen = 'UP', trend, periodLabel, previousLabel }: Props) {
  const delta = deltaPct(value, previous);
  const good = delta === null || delta === 0 ? null : (delta > 0) === (goodWhen === 'UP');
  const Icon = delta === null || delta === 0 ? Minus : delta > 0 ? ArrowUpRight : ArrowDownRight;
  return (
    <div className="lb-chart flex h-full flex-col justify-between gap-1">
      <div>
        <div className="num text-title font-semibold tracking-tight text-ink sm:text-3xl sm:leading-tight" title={formatFull(value, unit)} data-testid="kpi-value">
          {formatCompact(value, unit, true)}
        </div>
        {periodLabel && <div className="text-xs text-ink-subtle">{periodLabel}</div>}
      </div>
      <div className="flex items-end justify-between gap-2">
        {previous !== null && previous !== undefined ? (
          <div className="min-w-0 text-xs" data-testid="kpi-delta-box">
            <div className={`flex items-center gap-1 whitespace-nowrap ${good === null ? 'text-ink-muted' : good ? 'text-success-fg' : 'text-danger-fg'}`} data-testid="kpi-delta">
              <Icon className="h-3.5 w-3.5 shrink-0" aria-hidden />
              <span className="num font-medium">{delta === null ? '—' : formatPct(delta)}</span>
            </div>
            <div className="truncate text-ink-muted">so với {previousLabel ?? 'kỳ trước'} ({formatCompact(previous, unit)})</div>
          </div>
        ) : <span />}
        {trend && <div className="shrink-0"><Sparkline values={trend} /></div>}
      </div>
    </div>
  );
}
