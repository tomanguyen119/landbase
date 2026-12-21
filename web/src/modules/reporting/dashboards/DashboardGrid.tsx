import { GripHorizontal, MoveDiagonal2 } from 'lucide-react';
import { useEffect, useRef, useState, type PointerEvent as RPointerEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { COLS, flow, keyStep, move, resize, type Box } from './layout';

export const ROW_H = 76, GAP = 12;

/** Phone layout: 1 = half width (a small tile paired with its neighbour), 2 = full width. Runs of small tiles pair up; an odd last one goes full. */
export function pairSmallTiles(order: Box[]): Map<string, 1 | 2> {
  const small = (b: Box) => b.w <= 3 && b.h <= 2;
  const span = new Map<string, 1 | 2>();
  for (let i = 0; i < order.length;) {
    if (!small(order[i]!)) { span.set(order[i]!.key, 2); i++; continue; }
    let j = i;
    while (j < order.length && small(order[j]!)) j++;
    for (let k = i; k < j; k++) span.set(order[k]!.key, (j - i) % 2 === 1 && k === j - 1 ? 2 : 1);
    i = j;
  }
  return span;
}

function useNarrow(query = '(max-width: 767px)') {
  const [narrow, setNarrow] = useState(() => typeof window !== 'undefined' && !!window.matchMedia && window.matchMedia(query).matches);
  useEffect(() => {
    if (!window.matchMedia) return;
    const mq = window.matchMedia(query);
    const on = () => setNarrow(mq.matches);
    mq.addEventListener?.('change', on);
    return () => mq.removeEventListener?.('change', on);
  }, [query]);
  return narrow;
}

/**
 * 12-column dashboard grid. View: widgets at their grid place (one column in reading order on narrow screens). Edit: drag the grip to move, the
 * corner to resize (pointer), or focus the grip and use the arrow keys (move) / Shift + arrows (resize); the others make room (layout.ts).
 */
export function DashboardGrid({ boxes, editing, onChange, render }: { boxes: Box[]; editing: boolean; onChange?: (b: Box[]) => void;
  render: (key: string) => ReactNode }) {
  const { t } = useTranslation();
  const narrow = useNarrow();
  const ref = useRef<HTMLDivElement>(null);
  const drag = useRef<{ key: string; mode: 'move' | 'resize'; sx: number; sy: number; start: Box; base: Box[] } | null>(null);
  const [live, setLive] = useState<string | null>(null);

  const begin = (e: RPointerEvent, key: string, mode: 'move' | 'resize') => {
    const start = boxes.find((b) => b.key === key);
    if (!start || !onChange) return;
    e.preventDefault();
    (e.target as Element).setPointerCapture?.(e.pointerId);
    drag.current = { key, mode, sx: e.clientX, sy: e.clientY, start, base: boxes };
    setLive(key);
  };
  const moveTo = (e: RPointerEvent) => {
    const d = drag.current;
    if (!d || !onChange || !ref.current) return;
    const colW = (ref.current.clientWidth + GAP) / COLS;
    const dx = Math.round((e.clientX - d.sx) / colW), dy = Math.round((e.clientY - d.sy) / (ROW_H + GAP));
    onChange(d.mode === 'move' ? move(d.base, d.key, d.start.x + dx, d.start.y + dy) : resize(d.base, d.key, d.start.w + dx, d.start.h + dy));
  };
  const end = () => { drag.current = null; setLive(null); };

  if (narrow && !editing) {
    // phones: reading order; runs of small tiles (KPI cards: ≤ 3 columns, ≤ 2 rows) pair up two per row (a lone one takes the full width).
    // A paired tile drops its decorative icon chip and lets its title wrap to two lines instead of truncating; it grows to fit.
    const order = flow(boxes);
    const span = pairSmallTiles(order);
    return (
      <div className="grid grid-cols-2 gap-3">
        {order.map((b) => {
          const half = span.get(b.key) === 1;
          const h = b.h * ROW_H + (b.h - 1) * GAP;
          return (
            <div key={b.key} style={half ? { minHeight: h } : { height: h }}
              className={half ? 'col-span-1 flex min-w-0 [&_h3]:line-clamp-2 [&_h3]:whitespace-normal [&_header>div>span[aria-hidden]]:hidden [&_section]:w-full [&_[data-testid=kpi-delta-box]>div+div]:hidden [&_div:has(>[data-testid=kpi-delta-box])]:flex-wrap [&_[data-testid=kpi-delta-box]]:shrink-0 [&_[data-testid=kpi-delta-box]+div]:ml-auto'
                : 'col-span-2 min-w-0'}>
              {render(b.key)}
            </div>
          );
        })}
      </div>
    );
  }
  return (
    <div ref={ref} className="grid" style={{ gridTemplateColumns: `repeat(${COLS}, minmax(0, 1fr))`, gridAutoRows: `${ROW_H}px`, gap: GAP }}
      onPointerMove={moveTo} onPointerUp={end} onPointerCancel={end}>
      {boxes.map((b) => (
        <div key={b.key} className={`relative min-w-0 ${live === b.key ? 'z-10 opacity-90 ring-2 ring-primary rounded-lg' : ''}`}
          style={{ gridColumn: `${b.x + 1} / span ${b.w}`, gridRow: `${b.y + 1} / span ${b.h}` }}>
          {render(b.key)}
          {editing && onChange && (
            <>
              <button type="button" className="absolute left-1/2 top-0 z-10 -translate-x-1/2 -translate-y-1/2 cursor-move touch-none rounded border border-line bg-surface-2 px-1.5 leading-none text-ink-muted focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary"
                aria-label={t('dashboards.moveHint')} title={t('dashboards.moveHint')}
                onPointerDown={(e) => begin(e, b.key, 'move')}
                onKeyDown={(e) => { const next = keyStep(boxes, b.key, e.key, e.shiftKey); if (next) { e.preventDefault(); onChange(next); } }}>
                <GripHorizontal className="h-4 w-4" aria-hidden />
              </button>
              <span aria-hidden className="absolute bottom-0.5 right-0.5 cursor-se-resize touch-none rounded p-0.5 text-ink-subtle"
                onPointerDown={(e) => begin(e, b.key, 'resize')}>
                <MoveDiagonal2 className="h-3.5 w-3.5" />
              </span>
            </>
          )}
        </div>
      ))}
    </div>
  );
}
