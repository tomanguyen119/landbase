import { ArrowDownRight, ArrowUpRight, CalendarRange, Database, Minus } from 'lucide-react';
import { useId } from 'react';
import { deltaPct, formatCompact, formatFull, formatPct, type Unit } from './format';

type Props = {
  value: number | null; unit: Unit; previous?: number | null; goodWhen?: 'UP' | 'DOWN'; trend?: (number | null)[];
  periodLabel?: string; previousLabel?: string;
  /** What the value covers (date range of the view) – shown as the footer when there is no comparison or trend. */
  scope?: string;
  /** This value as a part of a larger figure on the same view (e.g. units on sale of all units) – a share bar replaces the scope footer. */
  share?: { of: number | null; label: string };
  /** Where the figure comes from (e.g. the dataset name) – fills the footer when the card has no comparison, share, scope or trend to show. */
  note?: string;
};

/**
 * Sparkline: the history as a brand-accent line over a soft gradient wash, the current period as a dot with a surface ring. No axes; the card
 * carries the numbers.
 */
export function Sparkline({ values, width = 120, height = 36 }: { values: (number | null)[]; width?: number; height?: number }) {
  const gid = useId().replace(/:/g, '');
  const nums = values.filter((v): v is number => v !== null);
  if (nums.length < 2) return null;
  const lo = Math.min(...nums), hi = Math.max(...nums);
  const x = (i: number) => 2 + ((width - 8) * i) / (values.length - 1);
  const y = (v: number) => (hi === lo ? height / 2 : 4 + ((height - 8) * (hi - v)) / (hi - lo));
  let d = '', pen = false, first: number | null = null, lastX = 0;
  values.forEach((v, i) => {
    if (v === null) { pen = false; return; }
    d += `${pen ? 'L' : 'M'}${x(i).toFixed(1)},${y(v).toFixed(1)}`;
    pen = true; first ??= x(i); lastX = x(i);
  });
  const contiguous = values.every((v) => v !== null);
  const li = values.length - 1, lv = values[li];
  return (
    <svg width={width} height={height} aria-hidden className="block overflow-visible">
      <defs>
        <linearGradient id={gid} x1="0" y1="0" x2="0" y2="1">
          <stop offset="0%" stopColor="var(--chart-brand)" stopOpacity={0.22} />
          <stop offset="100%" stopColor="var(--chart-brand)" stopOpacity={0} />
        </linearGradient>
      </defs>
      {contiguous && <path d={`${d}L${lastX.toFixed(1)},${height}L${(first ?? 0).toFixed(1)},${height}Z`} style={{ fill: `url(#${gid})` }} />}
      <path d={d} fill="none" strokeWidth={1.75} strokeLinejoin="round" strokeLinecap="round" style={{ stroke: 'var(--chart-brand)' }} />
      {lv !== null && lv !== undefined && (
        <circle cx={x(li)} cy={y(lv)} r={3.5} strokeWidth={2} style={{ fill: 'var(--chart-brand)', stroke: 'var(--chart-surface)' }} />
      )}
    </svg>
  );
}

/**
 * Stat tile: value (compact: tỷ / triệu, full value in the title), signed delta vs the named previous period as a pill – colour = direction ×
 * whether up is good, always with an arrow icon and the text, never colour alone – and an optional sparkline. Without a comparison or a trend
 * the full value is spelled out under the headline so the tile still reads complete.
 */
export function KpiCard({ value, unit, previous = null, goodWhen = 'UP', trend, periodLabel, previousLabel, scope, share, note }: Props) {
  const delta = deltaPct(value, previous);
  const good = delta === null || delta === 0 ? null : (delta > 0) === (goodWhen === 'UP');
  const Icon = delta === null || delta === 0 ? Minus : delta > 0 ? ArrowUpRight : ArrowDownRight;
  const hasPrev = previous !== null && previous !== undefined;
  const hasTrend = !!trend && trend.filter((v) => v !== null).length >= 2;
  const full = formatFull(value, unit);
  const ratio = share && share.of !== null && share.of > 0 && value !== null && value >= 0 && value <= share.of ? value / share.of : null;
  return (
    <div className="lb-chart flex h-full flex-col justify-between gap-2">
      <div className="min-w-0">
        {/* the period sits beside the figure when there is room, under it when not – one row saved for a two-line title */}
        <div className="flex flex-wrap items-baseline gap-x-2">
          <div className="font-display text-[1.75rem] font-semibold leading-tight tracking-tight text-ink tabular-nums" title={full} data-testid="kpi-value">
            {formatCompact(value, unit, true)}
          </div>
          {periodLabel && <div className="text-xs text-ink-subtle tabular-nums">{periodLabel}</div>}
        </div>
        {!hasPrev && !hasTrend && value !== null && full !== formatCompact(value, unit, true) && (
          <div className="mt-0.5 text-xs text-ink-subtle tabular-nums">{full}</div>
        )}
      </div>
      <div className="flex items-end justify-between gap-2">
        {hasPrev ? (
          <div className="min-w-0 text-xs" data-testid="kpi-delta-box">
            <div className={`inline-flex items-center gap-0.5 whitespace-nowrap rounded-full px-1.5 py-0.5 font-medium ${good === null ? 'bg-surface-2 text-ink-muted' : good ? 'bg-success-soft text-success-fg' : 'bg-danger-soft text-danger-fg'}`}
              data-testid="kpi-delta">
              <Icon className="h-3.5 w-3.5 shrink-0" aria-hidden />
              <span className="tabular-nums">{delta === null ? '—' : formatPct(delta)}</span>
            </div>
            <div className="mt-1 truncate text-ink-subtle" title={`so với ${previousLabel ?? 'kỳ trước'} (${formatFull(previous, unit)})`}>
              so với {previousLabel ?? 'kỳ trước'} <span className="tabular-nums">({formatCompact(previous, unit)})</span></div>
          </div>
        ) : !hasTrend && ratio !== null ? (
          <div className="min-w-0 flex-1 text-xs" data-testid="kpi-share">
            <div className="mb-1.5 h-1.5 overflow-hidden rounded-full bg-surface-2" aria-hidden>
              <div className="h-full rounded-full" style={{ width: `${Math.max(ratio * 100, 1)}%`, background: 'var(--chart-brand)' }} />
            </div>
            <div className="truncate text-ink-subtle">
              <span className="font-medium text-ink-muted tabular-nums">{(ratio * 100).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} %</span> của {share!.label}{' '}
              <span className="tabular-nums">({formatCompact(share!.of, unit)})</span>
            </div>
          </div>
        ) : !hasTrend && scope ? (
          <div className="inline-flex min-w-0 items-center gap-1 rounded-full bg-surface-2 px-2 py-0.5 text-xs text-ink-muted" data-testid="kpi-scope">
            <CalendarRange className="h-3.5 w-3.5 shrink-0" aria-hidden /><span className="truncate">{scope}</span>
          </div>
        ) : !hasTrend && note ? (
          <div className="flex min-w-0 flex-1 items-start gap-1.5 border-t border-line pt-2 text-xs leading-snug text-ink-subtle" data-testid="kpi-note">
            <Database className="mt-px h-3.5 w-3.5 shrink-0" aria-hidden /><span className="line-clamp-2" title={note}>{note}</span>
          </div>
        ) : <span />}
        {hasTrend && <div className="shrink-0"><Sparkline values={trend!} width={84} /></div>}
      </div>
    </div>
  );
}
