import { useCallback, useState } from 'react';
import { Tooltip, useEscape, useSize } from './common';
import { formatCategory, formatCompact, formatFull, type Unit } from './format';
import { MAX_SERIES, seriesVar } from './palette';

/** `color` pins a slice to a meaning (statusVar) instead of its slot. */
export type Slice = { label: string; value: number; color?: string };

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

/**
 * A "CODE – Name" label (projects, subdivisions) is cut to its code in the two-column legend, where the name would be cut mid-word anyway; the
 * full label stays in the row's title and the slice tooltip.
 */
export function legendShort(label: string): string {
  const m = /^(\S{2,12}) – ./.exec(label);
  return m && label.length > 16 ? m[1]! : label;
}

/**
 * Pie / donut for one measure over one dimension: 2px surface gap between slices, the total and its caption in the donut hole, a legend list in
 * slice order (largest first) with value and share, a tooltip per slice (pointer and keyboard); hovering a slice or its legend row highlights both.
 */
export function PieChart({ items, unit, donut = false, title }: { items: Slice[]; unit: Unit; donut?: boolean; title?: string }) {
  const [ref, size] = useSize<HTMLDivElement>();
  const [box, boxSize] = useSize<HTMLDivElement>();
  // legend beside the donut only when both fit without cutting a status name; else two columns under it, without the
  // share column (the share stays in the tooltip and in the donut hole on hover)
  const wide = boxSize.width >= 400;
  const [hover, setHover] = useState<number | null>(null);
  const close = useCallback(() => setHover(null), []);
  useEscape(hover !== null, close);
  const slices = pieSlices(items);
  const total = slices.reduce((a, s) => a + s.value, 0);
  const r = Math.max(10, Math.min(size.width, size.height) / 2 - 6);
  const cx = size.width / 2, cy = size.height / 2;
  let a = 0;
  const arcs = slices.map((s) => { const a0 = a; a += (s.value / total) * Math.PI * 2; return { ...s, a0, a1: a }; });

  const fade = (i: number) => (hover === null || hover === i ? 1 : 0.4);
  return (
    <div ref={box} className={`flex h-full gap-3 ${wide ? 'flex-row items-center' : 'flex-col'}`}>
      <div ref={ref} className="relative min-h-32 min-w-[7.5rem] flex-1 self-stretch overflow-hidden" onPointerLeave={close}>
        <svg width={size.width} height={size.height} role="img" aria-label={`${title ?? 'Biểu đồ tròn'}: ${slices.length} phần, tổng ${formatFull(total, unit)}`}>
          {arcs.map((s, i) => (
            <path key={s.label} data-mark="slice" d={arc(cx, cy, r, donut ? r * 0.66 : 0, s.a0, s.a1)} tabIndex={0} role="graphics-symbol"
              aria-label={`${formatCategory(s.label)}: ${formatFull(s.value, unit)} (${pct((s.value / total) * 100)})`}
              strokeWidth={2} strokeLinejoin="round" className="outline-none transition-opacity duration-150 focus-visible:opacity-80"
              style={{ fill: s.color ?? seriesVar(i), stroke: 'var(--chart-surface)', opacity: fade(i) }}
              onPointerMove={() => setHover(i)} onFocus={() => setHover(i)} onBlur={close} />
          ))}
          {donut && (
            <>
              <text x={cx} y={cy + (r > 60 ? 2 : 5)} textAnchor="middle" className={`fill-ink font-semibold tabular-nums ${r > 60 ? 'text-xl' : 'text-sm'}`}>
                {formatCompact(hover === null ? total : arcs[hover]?.value ?? total, unit)}
              </text>
              {r > 60 && (
                <text x={cx} y={cy + 20} textAnchor="middle" className="fill-ink-subtle text-[11px]">
                  {hover === null ? 'Tổng cộng' : pct(((arcs[hover]?.value ?? 0) / total) * 100)}
                </text>
              )}
            </>
          )}
        </svg>
        {hover !== null && arcs[hover] && (
          <Tooltip title={formatCategory(arcs[hover].label)} x={cx} y={8} width={size.width}
            rows={[{ label: pct((arcs[hover].value / total) * 100), value: formatFull(arcs[hover].value, unit), slot: hover, color: arcs[hover].color }]} />
        )}
      </div>
      <ul className={`grid min-w-0 gap-x-4 gap-y-1 text-xs ${wide ? 'w-[60%] max-w-80 shrink-0 grid-cols-1' : 'grid-cols-2'}`} aria-label="Chú giải" onPointerLeave={close}>
        {arcs.map((s, i) => (
          <li key={`${i}-${s.label}`} className="flex items-center gap-2 rounded px-1 py-0.5 transition-opacity duration-150" style={{ opacity: fade(i) }}
            onPointerEnter={() => setHover(i)}>
            <span aria-hidden className="inline-block h-2 w-2 shrink-0 rounded-[3px]" style={{ background: s.color ?? seriesVar(i) }} />
            <span className="min-w-0 flex-1 truncate text-ink-muted" title={formatCategory(s.label)}>{wide ? formatCategory(s.label) : legendShort(formatCategory(s.label))}</span>
            <span className="shrink-0 tabular-nums text-ink">{formatCompact(s.value, unit)}</span>
            {wide && <span className="w-11 shrink-0 text-right tabular-nums text-ink-subtle">{pct((s.value / total) * 100)}</span>}
          </li>
        ))}
      </ul>
    </div>
  );
}
