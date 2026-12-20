import { useCallback, useState } from 'react';
import { Legend, Tooltip, useEscape, useSize } from './common';
import { formatCategory, formatCompact, formatFull, type Unit } from './format';
import { MAX_SERIES, seriesVar } from './palette';

export type Slice = { label: string; value: number };

/** Positive slices, largest first; past eight the smallest fold into "Khác" so no slot is ever cycled. */
export function pieSlices(items: Slice[], max = MAX_SERIES): Slice[] {
  const pos = items.filter((s) => s.value > 0).sort((a, b) => b.value - a.value);
  if (pos.length <= max) return pos;
  const rest = pos.slice(max - 1).reduce((a, s) => a + s.value, 0);
  return [...pos.slice(0, max - 1), { label: 'Khác', value: rest }];
}

function arc(cx: number, cy: number, r: number, r0: number, a0: number, a1: number): string {
  const p = (r_: number, a: number) => `${(cx + r_ * Math.sin(a)).toFixed(2)},${(cy - r_ * Math.cos(a)).toFixed(2)}`;
  const large = a1 - a0 > Math.PI ? 1 : 0;
  if (a1 - a0 >= Math.PI * 2 - 1e-6) a1 = a0 + Math.PI * 2 - 1e-4;
  return r0 > 0
    ? `M${p(r, a0)}A${r},${r} 0 ${large} 1 ${p(r, a1)}L${p(r0, a1)}A${r0},${r0} 0 ${large} 0 ${p(r0, a0)}Z`
    : `M${cx},${cy}L${p(r, a0)}A${r},${r} 0 ${large} 1 ${p(r, a1)}Z`;
}

const pct = (v: number) => `${new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 1 }).format(v)} %`;

/** Pie / donut for one measure over one dimension: 2px surface gap between slices, legend with shares, a tooltip per slice (pointer and keyboard). */
export function PieChart({ items, unit, donut = false, title }: { items: Slice[]; unit: Unit; donut?: boolean; title?: string }) {
  const [ref, size] = useSize<HTMLDivElement>();
  const [hover, setHover] = useState<number | null>(null);
  const close = useCallback(() => setHover(null), []);
  useEscape(hover !== null, close);
  const slices = pieSlices(items);
  const total = slices.reduce((a, s) => a + s.value, 0);
  const r = Math.max(10, Math.min(size.width, size.height) / 2 - 6);
  const cx = size.width / 2, cy = size.height / 2;
  let a = 0;
  const arcs = slices.map((s) => { const a0 = a; a += (s.value / total) * Math.PI * 2; return { ...s, a0, a1: a }; });

  return (
    <div className="flex h-full flex-col gap-2 sm:flex-row sm:items-center">
      <div ref={ref} className="relative min-h-32 min-w-0 flex-1 self-stretch overflow-hidden" onPointerLeave={close}>
        <svg width={size.width} height={size.height} role="img" aria-label={`${title ?? 'Biểu đồ tròn'}: ${slices.length} phần, tổng ${formatFull(total, unit)}`}>
          {arcs.map((s, i) => (
            <path key={s.label} data-mark="slice" d={arc(cx, cy, r, donut ? r * 0.6 : 0, s.a0, s.a1)} tabIndex={0} role="graphics-symbol"
              aria-label={`${formatCategory(s.label)}: ${formatFull(s.value, unit)} (${pct((s.value / total) * 100)})`}
              strokeWidth={2} className="outline-none focus-visible:opacity-80"
              style={{ fill: seriesVar(i), stroke: 'var(--chart-surface)', opacity: hover === null || hover === i ? 1 : 0.55 }}
              onPointerMove={() => setHover(i)} onFocus={() => setHover(i)} onBlur={close} />
          ))}
          {donut && (
            <text x={cx} y={cy + 5} textAnchor="middle" className="num fill-ink text-sm font-semibold">{formatCompact(total, unit)}</text>
          )}
        </svg>
        {hover !== null && arcs[hover] && (
          <Tooltip title={formatCategory(arcs[hover].label)} x={cx} y={8} width={size.width}
            rows={[{ label: pct((arcs[hover].value / total) * 100), value: formatFull(arcs[hover].value, unit), slot: hover }]} />
        )}
      </div>
      <div className="sm:max-w-[45%]">
        <Legend items={arcs.map((s, i) => ({ label: formatCategory(s.label), slot: i, value: pct((s.value / total) * 100) }))} />
      </div>
    </div>
  );
}
