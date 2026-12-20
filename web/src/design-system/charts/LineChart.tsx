import { useCallback, useState, type KeyboardEvent } from 'react';
import { fitLabel, Legend, Tooltip, useEscape, useSize, type CategoryData } from './common';
import { formatCategory, formatCompact, formatFull, niceTicks } from './format';
import { seriesVar } from './palette';

/** Values as drawn: stacked ⇒ running totals across series (nulls count as 0 inside a stack). */
export function lineValues(data: CategoryData, stacked: boolean): (number | null)[][] {
  if (!stacked) return data.series.map((s) => s.values);
  const acc = data.categories.map(() => 0);
  return data.series.map((s) => s.values.map((v, i) => (acc[i] = acc[i]! + (v ?? 0))));
}

/** SVG path through the points, broken at nulls. */
export function linePath(points: ({ x: number; y: number } | null)[]): string {
  let d = '', pen = false;
  for (const p of points) {
    if (!p) { pen = false; continue; }
    d += `${pen ? 'L' : 'M'}${p.x.toFixed(1)},${p.y.toFixed(1)}`;
    pen = true;
  }
  return d;
}

type Props = { data: CategoryData; area?: boolean; stacked?: boolean; title?: string };

/**
 * Line / area chart over time categories: 2px lines, round joins, area wash at 10%, an end dot (r 4, 2px surface ring) per series. The crosshair
 * snaps to the nearest period (pointer) or steps with ← / → (keyboard) and the tooltip lists every series there.
 */
export function LineChart({ data, area = false, stacked = false, title }: Props) {
  const [ref, size] = useSize<HTMLDivElement>();
  const [idx, setIdx] = useState<number | null>(null);
  const close = useCallback(() => setIdx(null), []);
  useEscape(idx !== null, close);
  const n = data.categories.length;
  const vals = lineValues(data, stacked && area);
  const flat = vals.flat().filter((v): v is number => v !== null);
  const ticks = niceTicks(Math.min(0, ...flat), Math.max(0, ...flat), 4);
  const lo = ticks[0]!, hi = ticks[ticks.length - 1]!;
  const single = data.series.length === 1;
  const m = { l: 48, r: single ? 52 : 12, t: 10, b: 22 };
  const pw = Math.max(10, size.width - m.l - m.r), ph = Math.max(10, size.height - m.t - m.b);
  const x = (i: number) => (n <= 1 ? m.l + pw / 2 : m.l + (pw * i) / (n - 1));
  const y = (v: number) => m.t + (ph * (hi - v)) / (hi - lo);
  const labels = data.categories.map(formatCategory);
  const labelEvery = Math.max(1, Math.ceil(70 / Math.max(1, pw / Math.max(1, n))));
  const pts = vals.map((s) => s.map((v, i) => (v === null ? null : { x: x(i), y: y(v) })));

  const areaPath = (si: number) => {
    const top = pts[si]!;
    const below = stacked && si > 0 ? pts[si - 1]! : top.map((p, i) => (p ? { x: x(i), y: y(0) } : null));
    const upper = top.filter((p): p is { x: number; y: number } => p !== null);
    const lower = below.filter((p): p is { x: number; y: number } => p !== null).reverse();
    if (upper.length === 0) return '';
    return `${linePath(upper)}${lower.map((p) => `L${p.x.toFixed(1)},${p.y.toFixed(1)}`).join('')}Z`;
  };
  const onKey = (e: KeyboardEvent) => {
    if (e.key === 'ArrowRight') { setIdx((i) => Math.min(n - 1, (i ?? -1) + 1)); e.preventDefault(); }
    if (e.key === 'ArrowLeft') { setIdx((i) => Math.max(0, (i ?? n) - 1)); e.preventDefault(); }
  };
  const last = (si: number) => { for (let i = n - 1; i >= 0; i--) if (pts[si]![i]) return { i, p: pts[si]![i]! }; return null; };

  return (
    <div className="flex h-full flex-col gap-1">
      {!single && <Legend kind={area ? 'rect' : 'line'} items={data.series.map((s, i) => ({ label: s.label, slot: i }))} />}
      <div ref={ref} className="relative min-h-0 flex-1" onPointerLeave={close}>
        <svg width={size.width} height={size.height} role="img" aria-label={`${title ?? 'Biểu đồ đường'}: ${n} kỳ, ${data.series.length} chuỗi`}
          className="block overflow-visible">
          {ticks.map((t) => (
            <g key={t}>
              <line x1={m.l} x2={m.l + pw} y1={y(t)} y2={y(t)} style={{ stroke: t === 0 ? 'var(--chart-axis)' : 'var(--chart-grid)' }} strokeWidth={1} shapeRendering="crispEdges" />
              <text x={m.l - 6} y={y(t) + 4} textAnchor="end" className="fill-ink-muted text-[11px] num">{formatCompact(t, data.unit)}</text>
            </g>
          ))}
          {labels.map((l, i) => i % labelEvery === 0 && (
            <text key={i} x={x(i)} y={size.height - 6} textAnchor="middle" className="fill-ink-muted text-[11px]">{fitLabel(l, 70)}</text>
          ))}
          {area && data.series.map((_, si) => <path key={`a${si}`} d={areaPath(si)} style={{ fill: seriesVar(si), fillOpacity: 0.1 }} />)}
          {data.series.map((s, si) => (
            <path key={s.key} data-mark="line" d={linePath(pts[si]!)} fill="none" strokeWidth={2} strokeLinejoin="round" strokeLinecap="round"
              style={{ stroke: seriesVar(si) }} />
          ))}
          {idx !== null && <line x1={x(idx)} x2={x(idx)} y1={m.t} y2={m.t + ph} style={{ stroke: 'var(--chart-axis)' }} />}
          {data.series.map((s, si) => {
            const e = idx === null ? last(si) : pts[si]![idx] ? { i: idx, p: pts[si]![idx]! } : null;
            return e && <circle key={`d${s.key}`} cx={e.p.x} cy={e.p.y} r={4} strokeWidth={2} style={{ fill: seriesVar(si), stroke: 'var(--chart-surface)' }} />;
          })}
          {single && idx === null && (() => {
            const e = last(0);
            return e && <text x={e.p.x + 8} y={e.p.y + 4} className="fill-ink text-[11px] font-medium num">{formatCompact(data.series[0]!.values[e.i], data.unit)}</text>;
          })()}
          <rect data-testid="line-overlay" x={m.l} y={m.t} width={pw} height={ph} fill="transparent" tabIndex={0}
            aria-label={idx === null ? 'Dùng phím ← → để xem từng kỳ' : `${labels[idx]}: ${data.series.map((s) => `${s.label} ${formatFull(s.values[idx], data.unit)}`).join('; ')}`}
            className="outline-none focus-visible:stroke-primary" onKeyDown={onKey} onBlur={close}
            onFocus={() => setIdx((i) => i ?? n - 1)}
            onPointerMove={(e) => {
              const r = (e.currentTarget.ownerSVGElement as SVGSVGElement).getBoundingClientRect();
              const px = e.clientX - r.left;
              setIdx(n <= 1 ? 0 : Math.max(0, Math.min(n - 1, Math.round(((px - m.l) / pw) * (n - 1)))));
            }} />
        </svg>
        {idx !== null && (
          <Tooltip title={labels[idx] ?? ''} x={x(idx)} y={m.t} width={size.width}
            rows={data.series.map((s, si) => ({ label: s.label, value: formatFull(s.values[idx], data.unit), slot: si }))} />
        )}
      </div>
    </div>
  );
}
