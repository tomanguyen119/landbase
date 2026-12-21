import { useCallback, useState } from 'react';
import { barPath, fitLabel, Legend, Tooltip, useEscape, useSize, type CategoryData } from './common';
import { formatCategory, formatCompact, formatFull, niceTicks } from './format';
import { markVar } from './palette';

const GAP = 2, MAX_BAR = 28;

/** Value range of the chart: grouped ⇒ min / max of the values; stacked ⇒ the negative and positive stack totals. */
export function barDomain(data: CategoryData, stacked: boolean): [number, number] {
  let lo = 0, hi = 0;
  data.categories.forEach((_, i) => {
    if (stacked) {
      let pos = 0, neg = 0;
      for (const s of data.series) { const v = s.values[i] ?? 0; if (v >= 0) pos += v; else neg += v; }
      hi = Math.max(hi, pos); lo = Math.min(lo, neg);
    } else for (const s of data.series) { const v = s.values[i] ?? 0; hi = Math.max(hi, v); lo = Math.min(lo, v); }
  });
  return [lo, hi];
}

type Props = { data: CategoryData; orientation?: 'VERTICAL' | 'HORIZONTAL'; stacked?: boolean; title?: string };

/**
 * Bar / column chart: grouped or stacked, vertical or horizontal. Bars ≤ 28px thick with a 4px rounded data end, square at the baseline; a 2px
 * surface gap between touching bars and stacked segments; hairline grid. Each category is one hit target (pointer and keyboard) whose tooltip
 * lists every series; a single series gets direct value labels when they fit, several series get a legend.
 */
export function BarChart({ data, orientation = 'VERTICAL', stacked = false, title }: Props) {
  const [ref, size] = useSize<HTMLDivElement>();
  const [hover, setHover] = useState<{ i: number; x: number; y: number } | null>(null);
  const close = useCallback(() => setHover(null), []);
  useEscape(hover !== null, close);
  const horizontal = orientation === 'HORIZONTAL';
  const n = data.categories.length;
  const sCount = data.series.length;
  const [lo0, hi0] = barDomain(data, stacked);
  const ticks = niceTicks(lo0, hi0, horizontal ? Math.max(2, Math.floor(size.width / 110)) : 4);
  const lo = ticks[0]!, hi = ticks[ticks.length - 1]!;
  const single = sCount === 1;
  const labels = data.categories.map(formatCategory);
  // narrow bar charts (phones): a "CODE – Long name" category that cannot fit 40 % of the width shows its code on the axis; the full name
  // stays in the axis tooltip, the bar tooltip and the table view
  const axisRoom = Math.min(260, size.width * 0.4) - 10;
  const colBand = Math.max(1, (size.width - 60) / Math.max(1, n));
  // the same for columns: when a "CODE – name" label cannot fit its column band, every column shows its code
  const useCodes = labels.every((l) => / – /.test(l))
    && (horizontal ? labels.some((l) => l.length * 6.4 > axisRoom) : labels.some((l) => textW(l) + 4 > colBand));
  const axisLabels = useCodes ? labels.map((l) => l.split(' – ')[0]!) : labels;   // all codes or none, so the axis reads consistently

  // column charts show every category label when it fits its band – on one line, or wrapped onto two at the middle space ("31–60" / "ngày") –
  // and only thin out labels (every 2nd, 3rd…) when even two lines would collide
  const wrapped = axisLabels.map(splitLabel);
  const fitsOne = !horizontal && Math.max(0, ...axisLabels.map(textW)) + 4 <= colBand;
  const twoLines = !horizontal && !fitsOne && Math.max(0, ...wrapped.map(([a, b]) => Math.max(a.length, b.length) * 5.2)) + 3 <= colBand;   // two lines at 10px
  const m = horizontal
    // bar charts give the category axis what its longest label needs, up to 260px or 40 % of the width – names like "SRR – Saigon Riverside
    // Residences" read whole instead of being cut at a fixed 200px
    ? { l: Math.round(Math.max(64, Math.min(260, size.width * 0.4, Math.max(0, ...axisLabels.map((l) => l.length)) * 6.4 + 14))), r: single ? 60 : 12, t: 4, b: 22 }
    : { l: 52, r: 8, t: single ? 18 : 8, b: twoLines ? 36 : 24 };
  const pw = Math.max(10, size.width - m.l - m.r), ph = Math.max(10, size.height - m.t - m.b);
  const band = (horizontal ? ph : pw) / Math.max(1, n);
  const groupSpan = band * 0.72;
  const thick = stacked || single ? Math.min(MAX_BAR, groupSpan) : Math.min(MAX_BAR, (groupSpan - GAP * (sCount - 1)) / sCount);
  const groupW = stacked || single ? thick : thick * sCount + GAP * (sCount - 1);
  const value = (v: number) => (horizontal ? m.l + (pw * (v - lo)) / (hi - lo) : m.t + (ph * (hi - v)) / (hi - lo));
  const base = value(0);
  // direct value labels only when every one fits: on a column chart each label must fit its band (no "945 triệu902 triệu"); a bar chart
  // needs room after the longest bar. Otherwise the values stay in the tooltip and the table view.
  const widest = single ? Math.max(0, ...(data.series[0]?.values ?? []).map((v) => (v === null ? 0 : formatCompact(v, data.unit).length * 6.4))) : 0;
  const directLabels = single && n <= 14 && (horizontal ? band >= 14 && widest <= m.r + 4 : band >= 30 && widest <= band - 6);

  const bars: { key: string; i: number; d: string; slot: number; label?: { x: number; y: number; text: string; anchor: 'start' | 'middle' } }[] = [];
  data.categories.forEach((_, i) => {
    const start = (horizontal ? m.t : m.l) + band * i + (band - groupW) / 2;
    let pos = 0, neg = 0;
    data.series.forEach((s, si) => {
      const v = s.values[i];
      if (v === null || v === undefined || v === 0) return;
      const off = stacked ? 0 : si * (thick + GAP);
      let a: number, b: number, outer: boolean;
      if (stacked) {
        const from = v >= 0 ? pos : neg;
        const to = from + v;
        if (v >= 0) pos = to; else neg = to;
        a = value(from); b = value(to);
        outer = data.series.slice(si + 1).every((o) => { const w = o.values[i] ?? 0; return v >= 0 ? w <= 0 : w >= 0; });
        // 2px surface gap between stacked segments: trim the baseline side of every segment that sits on another one
        if (from !== 0) a += (v >= 0 ? (horizontal ? GAP : -GAP) : (horizontal ? -GAP : GAP));
      } else { a = base; b = value(v); outer = true; }
      const lenStart = Math.min(a, b), len = Math.abs(b - a);
      const dir = horizontal ? (v >= 0 ? 'right' : 'left') : (v >= 0 ? 'up' : 'down');
      const d = horizontal ? barPath(lenStart, start + off, len, thick, dir, outer) : barPath(start + off, lenStart, thick, len, dir, outer);
      const text = formatCompact(v, data.unit);
      bars.push({ key: `${i}-${si}`, i, d, slot: si,
        label: directLabels ? (horizontal ? { x: (v >= 0 ? lenStart + len : lenStart) + 4, y: start + thick / 2 + 4, text, anchor: 'start' }
          : { x: start + off + thick / 2, y: (v >= 0 ? lenStart : lenStart + len) - 4, text, anchor: 'middle' }) : undefined });
    });
  });

  const labelEvery = fitsOne || twoLines ? 1 : Math.max(1, Math.ceil((horizontal ? 14 : 64) / Math.max(1, band)));
  const summary = `${title ?? 'Biểu đồ cột'}: ${n} nhóm, ${sCount} chuỗi`;
  const show = (i: number, x: number, y: number) => setHover({ i, x, y });

  return (
    <div className="flex h-full flex-col gap-1">
      {!single && <Legend items={data.series.map((s, i) => ({ label: s.label, slot: i, color: s.color }))} />}
      <div ref={ref} className="relative min-h-0 flex-1" onPointerLeave={close}>
        <svg width={size.width} height={size.height} role="img" aria-label={summary} className="block overflow-visible">
          {ticks.map((t) => {
            const p = value(t);
            return horizontal
              ? <g key={t}><line x1={p} x2={p} y1={m.t} y2={m.t + ph} strokeDasharray={t === 0 ? undefined : '2 4'} style={{ stroke: t === 0 ? 'var(--chart-axis)' : 'var(--chart-grid)' }} strokeWidth={1} />
                  <text x={p} y={size.height - 6} textAnchor="middle" className="fill-ink-subtle text-[11px] tabular-nums">{formatCompact(t, data.unit)}</text></g>
              : <g key={t}><line x1={m.l} x2={m.l + pw} y1={p} y2={p} strokeDasharray={t === 0 ? undefined : '2 4'} style={{ stroke: t === 0 ? 'var(--chart-axis)' : 'var(--chart-grid)' }} strokeWidth={1} />
                  <text x={m.l - 8} y={p + 4} textAnchor="end" className="fill-ink-subtle text-[11px] tabular-nums">{formatCompact(t, data.unit)}</text></g>;
          })}
          {hover && (horizontal
            ? <rect x={m.l} y={m.t + band * hover.i} width={pw} height={band} rx={4} className="fill-surface-2" />
            : <rect x={m.l + band * hover.i} y={m.t} width={band} height={ph} rx={4} className="fill-surface-2" />)}
          {hover && ticks.includes(0) && (horizontal
            ? <line x1={base} x2={base} y1={m.t} y2={m.t + ph} style={{ stroke: 'var(--chart-axis)' }} />
            : <line x1={m.l} x2={m.l + pw} y1={base} y2={base} style={{ stroke: 'var(--chart-axis)' }} />)}
          {bars.map((b) => <path key={b.key} d={b.d} data-mark="bar" className="transition-opacity duration-150"
            style={{ fill: data.series[b.slot]?.color ?? markVar(b.slot, sCount), opacity: hover && hover.i !== b.i ? 0.45 : 1 }} />)}
          {bars.map((b) => b.label && (
            <text key={`l${b.key}`} x={b.label.x} y={b.label.y} textAnchor={b.label.anchor} className="fill-ink-muted text-[11px] font-medium tabular-nums">{b.label.text}</text>
          ))}
          {labels.map((l, i) => i % labelEvery === 0 && (horizontal
            ? <text key={i} x={m.l - 6} y={m.t + band * i + band / 2 + 4} textAnchor="end" className="fill-ink-muted text-xs"><title>{l}</title>{fitLabel(axisLabels[i]!, m.l - 10)}</text>
            : twoLines
              ? <text key={i} x={m.l + band * i + band / 2} y={size.height - 18} textAnchor="middle" className="fill-ink-subtle text-[10px] tabular-nums">
                  <title>{l}</title><tspan x={m.l + band * i + band / 2}>{wrapped[i]![0]}</tspan><tspan x={m.l + band * i + band / 2} dy={12}>{wrapped[i]![1]}</tspan></text>
              : <text key={i} x={m.l + band * i + band / 2} y={size.height - 6} textAnchor="middle" className="fill-ink-subtle text-[11px] tabular-nums">
                <title>{l}</title>{fitLabel(axisLabels[i]!, band * labelEvery - 4)}</text>))}
          {data.categories.map((_, i) => (
            <rect key={`h${i}`} data-testid="bar-hit" tabIndex={0} role="graphics-symbol"
              aria-label={`${labels[i]}: ${data.series.map((s) => `${s.label} ${formatFull(s.values[i], data.unit)}`).join('; ')}`}
              x={horizontal ? m.l : m.l + band * i} y={horizontal ? m.t + band * i : m.t} width={horizontal ? pw : band} height={horizontal ? band : ph}
              fill="transparent" className="cursor-default outline-none focus-visible:stroke-primary"
              onPointerMove={(e) => { const r = (e.currentTarget.ownerSVGElement as SVGSVGElement).getBoundingClientRect(); show(i, e.clientX - r.left, e.clientY - r.top); }}
              onFocus={() => show(i, horizontal ? m.l + pw / 2 : m.l + band * i + band / 2, horizontal ? m.t + band * i : m.t)}
              onBlur={close} />
          ))}
        </svg>
        {hover && (
          <Tooltip title={labels[hover.i] ?? ''} x={hover.x} y={hover.y} width={size.width}
            rows={data.series.map((s, si) => ({ label: s.label, value: formatFull(s.values[hover.i], data.unit), slot: si, color: s.color ?? markVar(si, sCount) }))} />
        )}
      </div>
    </div>
  );
}

/** Approximate rendered width of an 11px axis label. */
const textW = (s: string) => s.length * 5.7;
/** A label split at the space that keeps its longer line shortest (["31–60", "ngày"]); a label without a space stays on the first line. */
function splitLabel(l: string): [string, string] {
  const spaces = [...l].map((c, i) => (c === ' ' || c === '\u00a0' ? i : -1)).filter((i) => i > 0);
  if (spaces.length === 0) return [l, ''];
  const longer = (i: number) => Math.max(i, l.length - i - 1);
  const cut = spaces.reduce((best, i) => (longer(i) < longer(best) ? i : best));
  return [l.slice(0, cut), l.slice(cut + 1)];
}
