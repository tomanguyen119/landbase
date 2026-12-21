import { AlertTriangle, Inbox } from 'lucide-react';
import { useEffect, useLayoutEffect, useRef, useState, type ReactNode, type RefObject } from 'react';
import { seriesVar } from './palette';
export { markVar } from './palette';
import type { Unit } from './format';

// Chart variables ship in the static design-system/tokens.css (ADR-108: CSP style-src 'self' blocks runtime <style> injection).

/**
 * Category data shared by bar, line and pie: one value per category per series (null = no value). `color` pins a series to a meaning (a status
 * colour – statusVar) instead of its categorical slot.
 */
export type ChartSeries = { key: string; label: string; values: (number | null)[]; color?: string };
export type CategoryData = { categories: string[]; series: ChartSeries[]; unit: Unit };

const cx = (...c: Array<string | false | null | undefined>) => c.filter(Boolean).join(' ');

/** Width / height of an element (ResizeObserver); a fallback size where layout is not measured (tests, SSR). */
export function useSize<T extends HTMLElement>(fallback = { width: 480, height: 240 }): [RefObject<T>, { width: number; height: number }] {
  const ref = useRef<T>(null);
  const [size, setSize] = useState(fallback);
  useLayoutEffect(() => {
    const el = ref.current;
    if (!el) return;
    const read = () => {
      const r = el.getBoundingClientRect();
      if (r.width > 0 && r.height > 0) setSize({ width: Math.round(r.width), height: Math.round(r.height) });
    };
    read();
    if (typeof ResizeObserver === 'undefined') return;
    const ro = new ResizeObserver(read);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);
  return [ref, size];
}

export type ChartState = { loading?: boolean; error?: unknown; refetching?: boolean; empty?: boolean; onRetry?: () => void;
  errorText?: (e: unknown) => string };

/**
 * Loading / error / empty / ready frame. A refetch keeps the previous render at reduced opacity (no skeleton, no layout jump).
 */
export function ChartFrame({ loading, error, refetching, empty, onRetry, errorText, children, className }: ChartState & { children: ReactNode;
  className?: string }) {
  if (loading) return (
    <div role="status" className={cx('flex h-full min-h-24 flex-col justify-end gap-2 p-1', className)}>
      <span className="sr-only">Đang tải dữ liệu…</span>
      <div aria-hidden className="flex h-full min-h-16 items-end gap-2">
        {[45, 70, 55, 85, 60, 75, 50].map((h, i) => <div key={i} className="lb-skeleton flex-1 rounded-t" style={{ height: `${h}%` }} />)}
      </div>
      <div aria-hidden className="lb-skeleton h-2 w-1/3 rounded" />
    </div>
  );
  if (error) return (
    <div role="alert" className={cx('flex h-full min-h-24 flex-col items-center justify-center gap-2 p-2 text-center text-sm text-danger-fg', className)}>
      <AlertTriangle className="h-5 w-5" aria-hidden />
      <span>{errorText ? errorText(error) : 'Không tải được dữ liệu.'}</span>
      {onRetry && <button type="button" className="rounded-md border border-line-strong px-2.5 py-1 text-xs font-medium text-ink transition-colors duration-fast hover:bg-surface-2 focus-visible:outline focus-visible:outline-2 focus-visible:outline-focus" onClick={onRetry}>Thử lại</button>}
    </div>
  );
  if (empty) return (
    <div className={cx('flex h-full min-h-24 flex-col items-center justify-center gap-2 text-sm text-ink-muted', className)}>
      <span className="flex h-9 w-9 items-center justify-center rounded-full bg-surface-2 text-ink-subtle"><Inbox className="h-4 w-4" aria-hidden /></span>
      Không có dữ liệu trong phạm vi đang xem.
    </div>
  );
  return <div className={cx('lb-chart h-full transition-opacity', refetching && 'opacity-50', className)} aria-busy={refetching || undefined}>{children}</div>;
}

/** Legend: the mark beside the name (rect for bars / slices, short line for lines); the text keeps the ink colour. `color` overrides the slot. */
export function Legend({ items, kind = 'rect' }: { items: { label: string; slot: number; value?: string; color?: string }[]; kind?: 'rect' | 'line' }) {
  return (
    <ul className="flex flex-wrap gap-x-4 gap-y-1 text-caption text-ink-muted" aria-label="Chú giải">
      {items.map((it) => (
        <li key={`${it.slot}-${it.label}`} className="flex items-center gap-1.5">
          {kind === 'rect'
            ? <span aria-hidden className="inline-block h-2 w-2 rounded-[3px]" style={{ background: it.color ?? seriesVar(it.slot) }} />
            : <span aria-hidden className="inline-block h-0.5 w-3 rounded" style={{ background: it.color ?? seriesVar(it.slot) }} />}
          <span>{it.label}</span>
          {it.value && <span className="num text-ink">{it.value}</span>}
        </li>
      ))}
    </ul>
  );
}

export type TooltipRow = { label: string; value: string; slot: number; color?: string };
/** Tooltip: value first (strong), series name after, keyed by a short line of the series colour. Positioned inside the chart box. */
export function Tooltip({ title, rows, x, y, width }: { title: string; rows: TooltipRow[]; x: number; y: number; width: number }) {
  const left = Math.min(Math.max(4, x + 12), Math.max(4, width - 220));
  return (
    <div role="tooltip" className="pointer-events-none absolute z-10 w-52 rounded-lg border border-line bg-surface-elevated px-2.5 py-2 text-caption shadow-popover"
      style={{ left, top: Math.max(4, y - 8) }}>
      <div className="mb-1 font-medium text-ink-muted">{title}</div>
      {rows.map((r) => (
        <div key={`${r.slot}-${r.label}`} className="flex items-center gap-1.5 py-px">
          <span aria-hidden className="inline-block h-2 w-2 shrink-0 rounded-full" style={{ background: r.color ?? seriesVar(r.slot) }} />
          <span className="num font-semibold text-ink">{r.value}</span>
          <span className="truncate text-ink-muted">{r.label}</span>
        </div>
      ))}
    </div>
  );
}

/** Shortens a label to fit roughly `px` pixels at 11px text (the full label stays in the tooltip and the table). */
export function fitLabel(label: string, px: number): string {
  const max = Math.max(3, Math.floor(px / 6.2));
  return label.length <= max ? label : `${label.slice(0, max - 1)}…`;
}

/** Path of a bar with a 4px rounded data end and a square baseline end. dir: the side the data end faces. */
export function barPath(x: number, y: number, w: number, h: number, dir: 'up' | 'down' | 'right' | 'left', round = true): string {
  if (w <= 0 || h <= 0) return '';
  const r = round ? Math.min(4, w / 2, h / 2) : 0;
  switch (dir) {
    case 'up': return `M${x},${y + h}V${y + r}Q${x},${y} ${x + r},${y}H${x + w - r}Q${x + w},${y} ${x + w},${y + r}V${y + h}Z`;
    case 'down': return `M${x},${y}V${y + h - r}Q${x},${y + h} ${x + r},${y + h}H${x + w - r}Q${x + w},${y + h} ${x + w},${y + h - r}V${y}Z`;
    case 'right': return `M${x},${y}H${x + w - r}Q${x + w},${y} ${x + w},${y + r}V${y + h - r}Q${x + w},${y + h} ${x + w - r},${y + h}H${x}Z`;
    default: return `M${x + w},${y}H${x + r}Q${x},${y} ${x},${y + r}V${y + h - r}Q${x},${y + h} ${x + r},${y + h}H${x + w}Z`;
  }
}

/** Closes a tooltip when the pointer leaves or Escape is pressed. */
export function useEscape(active: boolean, close: () => void) {
  useEffect(() => {
    if (!active) return;
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && close();
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [active, close]);
}
