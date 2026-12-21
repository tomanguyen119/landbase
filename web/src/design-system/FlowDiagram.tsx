import {
  Ban, Check, CircleDot, CirclePlay, CircleX, Flag, GitBranch, Lock, Maximize, Minus, Plus, Scan, ShieldCheck, SkipForward, Split, SquarePlus,
  Timer, TriangleAlert, Wrench, type LucideIcon,
} from 'lucide-react';
import { memo, useCallback, useEffect, useId, useMemo, useRef, useState, type KeyboardEvent, type PointerEvent as ReactPointerEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { EdgeKind, StepKind, StepState } from '../platform/processes/types';
import { layoutFlow, NODE_H, NODE_W, type FlowLayout, type LayoutDirection, type LayoutNode } from './FlowDiagramLayout';
import { cx, focusRing } from './utils';

/**
 * FlowDiagram (ADR-121): an SVG process diagram with automatic layered layout, swim lanes, zoom (buttons, Ctrl/⌘ + wheel, pinch), pan (drag),
 * fit-to-screen and full keyboard access (nodes are buttons, arrow keys move spatially, Enter / Space opens the details, + / − / 0 zoom).
 * Colours come only from design tokens (Tailwind fill-* / stroke-* classes), so the light and dark themes work without code. No
 * runtime <style> and no dependency (Mermaid injects <style>, blocked by CSP style-src 'self'). State is shown by colour AND an icon AND text.
 */

export type FlowNode = {
  id: string;
  label: string;
  kind: StepKind;
  lane?: string;
  state?: StepState;
  /** Optional / exception-only steps are drawn with a dashed border. */
  optional?: boolean;
  /** Small second line (e.g. responsible department or module). */
  caption?: string;
};
export type FlowEdge = { from: string; to: string; label?: string; kind?: EdgeKind };

const MIN_K = 0.2, MAX_K = 2.5;
const clamp = (k: number) => Math.min(MAX_K, Math.max(MIN_K, k));

const KIND_ICON: Record<StepKind, LucideIcon> = {
  start: CirclePlay, end: Flag, task: Wrench, approval: ShieldCheck, decision: GitBranch, parallel: Split, event: Timer, exception: TriangleAlert,
  subprocess: SquarePlus,
};
export const STATE_ICON: Record<StepState, LucideIcon> = {
  done: Check, current: CircleDot, pending: Minus, blocked: Lock, error: CircleX, skipped: SkipForward,
};
const KIND_CLS: Record<StepKind, string> = {
  start: 'fill-success-soft stroke-success',
  end: 'fill-surface-2 stroke-ink-muted',
  task: 'fill-surface stroke-line-strong',
  approval: 'fill-info-soft stroke-info',
  decision: 'fill-warning-soft stroke-warning',
  parallel: 'fill-surface-2 stroke-ink-subtle',
  event: 'fill-map-accent-soft stroke-map-accent',
  exception: 'fill-danger-soft stroke-danger',
  subprocess: 'fill-primary-soft stroke-primary',
};
export const STATE_CLS: Record<StepState, { shape: string; icon: string; badge: string }> = {
  done: { shape: 'fill-success-soft stroke-success', icon: 'text-success-fg', badge: 'bg-success-soft text-success-fg border-success/30' },
  current: { shape: 'fill-primary-soft stroke-primary', icon: 'text-primary-dark', badge: 'bg-primary-soft text-primary-dark border-primary/30' },
  pending: { shape: 'fill-surface stroke-line-strong', icon: 'text-ink-subtle', badge: 'bg-surface-2 text-ink-muted border-line' },
  blocked: { shape: 'fill-warning-soft stroke-warning', icon: 'text-warning-fg', badge: 'bg-warning-soft text-warning-fg border-warning/30' },
  error: { shape: 'fill-danger-soft stroke-danger', icon: 'text-danger-fg', badge: 'bg-danger-soft text-danger-fg border-danger/30' },
  skipped: { shape: 'fill-surface-2 stroke-line-strong', icon: 'text-ink-subtle', badge: 'bg-surface-2 text-ink-subtle border-line' },
};
const EDGE_CLS: Record<EdgeKind, { line: string; head: string; dash?: string; width: number }> = {
  normal: { line: 'stroke-ink-subtle', head: 'fill-ink-subtle', width: 1.5 },
  optional: { line: 'stroke-ink-subtle', head: 'fill-ink-subtle', dash: '6 4', width: 1.5 },
  exception: { line: 'stroke-danger', head: 'fill-danger', dash: '4 3', width: 1.5 },
  parallel: { line: 'stroke-ink-muted', head: 'fill-ink-muted', width: 2.5 },
  data: { line: 'stroke-map-accent', head: 'fill-map-accent', dash: '1 5', width: 2 },
};
const EDGE_KINDS: EdgeKind[] = ['normal', 'optional', 'exception', 'parallel', 'data'];

/** Splits a label into at most `lines` lines of about `max` characters (word wrap, ellipsis on overflow). */
export function wrapLabel(text: string, max: number, lines = 2): string[] {
  const words = text.split(/\s+/).filter(Boolean);
  const out: string[] = [];
  let line = '';
  for (let i = 0; i < words.length; i++) {
    const w = words[i]!;
    const next = line ? `${line} ${w}` : w;
    if (next.length <= max || !line) { line = next; continue; }
    out.push(line);
    line = w;
    if (out.length === lines) break;
  }
  if (out.length < lines && line) out.push(line);
  const used = out.join(' ').length;
  if (used < text.trim().replace(/\s+/g, ' ').length || out.some((l) => l.length > max)) {
    const last = out.length - 1;
    out[last] = `${out[last]!.slice(0, Math.max(1, max - 1)).trimEnd()}…`;
  }
  return out;
}

function Shape({ kind, w, h, cls, dash, strong }: { kind: StepKind; w: number; h: number; cls: string; dash?: string; strong: boolean }) {
  const common = { className: cls, strokeWidth: strong ? 2.75 : 1.5, strokeDasharray: dash };
  switch (kind) {
    case 'decision': return <polygon points={`${w / 2},0 ${w},${h / 2} ${w / 2},${h} 0,${h / 2}`} {...common} />;
    case 'parallel': return <polygon points={`16,0 ${w - 16},0 ${w},${h / 2} ${w - 16},${h} 16,${h} 0,${h / 2}`} {...common} />;
    case 'start': case 'event': return <rect width={w} height={h} rx={h / 2} {...common} />;
    case 'end': return (
      <>
        <rect width={w} height={h} rx={h / 2} {...common} />
        <rect x={4} y={4} width={w - 8} height={h - 8} rx={(h - 8) / 2} className={cx(cls, 'fill-none')} strokeWidth={1} />
      </>
    );
    case 'subprocess': return (
      <>
        <rect width={w} height={h} rx={10} {...common} />
        <rect x={4} y={4} width={w - 8} height={h - 8} rx={7} className={cx(cls, 'fill-none')} strokeWidth={1} />
      </>
    );
    case 'approval': return (
      <>
        <rect width={w} height={h} rx={10} {...common} />
        <rect x={0} y={0} width={6} height={h} rx={3} className="fill-info stroke-none" />
      </>
    );
    default: return <rect width={w} height={h} rx={10} {...common} />;
  }
}

type NodeProps = {
  node: FlowNode; box: LayoutNode; selected: boolean; focused: boolean; tabbable: boolean; ariaLabel: string; kindLabel: string;
  onActivate: (id: string) => void; onKey: (e: KeyboardEvent<SVGGElement>, id: string) => void; onFocus: (id: string) => void; onBlur: () => void;
};

const NodeView = memo(function NodeView({ node, box, selected, focused, tabbable, ariaLabel, kindLabel, onActivate, onKey, onFocus, onBlur }: NodeProps) {
  const narrow = node.kind === 'decision' || node.kind === 'parallel';
  const lines = wrapLabel(node.label, narrow ? 15 : 22, 2);
  const KindIcon = KIND_ICON[node.kind];
  const StateIcon = node.state ? STATE_ICON[node.state] : null;
  const cls = node.state ? STATE_CLS[node.state].shape : KIND_CLS[node.kind];
  const dash = node.state === 'skipped' ? '2 4' : node.optional ? '6 4' : undefined;
  const caption = node.caption ?? kindLabel;
  const textTop = box.h / 2 - (lines.length * 15 + (caption ? 13 : 0)) / 2 + 11;
  return (
    <g data-flow-node={node.id} role="button" tabIndex={tabbable ? 0 : -1} aria-label={ariaLabel} aria-pressed={selected}
      transform={`translate(${box.x},${box.y})`} className="cursor-pointer outline-none"
      onClick={() => onActivate(node.id)} onKeyDown={(e) => onKey(e, node.id)} onFocus={() => onFocus(node.id)} onBlur={onBlur}>
      <title>{node.label}</title>
      {(focused || selected) && (
        <rect x={-5} y={-5} width={box.w + 10} height={box.h + 10} rx={14}
          className={cx('fill-none', focused ? 'stroke-focus' : 'stroke-primary')} strokeWidth={focused ? 2.5 : 1.5}
          strokeDasharray={focused ? undefined : '4 3'} />
      )}
      <Shape kind={node.kind} w={box.w} h={box.h} cls={cls} dash={dash} strong={selected || node.state === 'current'} />
      <KindIcon x={narrow ? box.w / 2 - 7 : 12} y={narrow ? 6 : 8} width={14} height={14} className="text-ink-muted" aria-hidden />
      {StateIcon && (
        <g aria-hidden>
          <circle cx={box.w - 12} cy={12} r={10} className={cx('stroke-[1.5]', STATE_CLS[node.state!].shape)} />
          <StateIcon x={box.w - 19} y={5} width={14} height={14} className={STATE_CLS[node.state!].icon} />
        </g>
      )}
      <text textAnchor="middle" className={cx('select-none text-[13px] font-medium', node.state === 'skipped' ? 'fill-ink-subtle' : 'fill-ink')} aria-hidden>
        {lines.map((l, i) => <tspan key={i} x={box.w / 2} y={textTop + i * 15}>{l}</tspan>)}
        {caption && <tspan x={box.w / 2} y={textTop + lines.length * 15 + 1} className="fill-ink-muted text-[10.5px] font-normal">{wrapLabel(caption, narrow ? 18 : 28, 1)[0]}</tspan>}
      </text>
    </g>
  );
});

/** Next node from `from` in the arrow direction: nearest centre in a 90° cone, preferring alignment. */
export function spatialNext(layout: FlowLayout, from: string, key: string): string | null {
  const cur = layout.nodes.find((n) => n.id === from);
  if (!cur) return null;
  const c = (n: LayoutNode) => ({ x: n.x + n.w / 2, y: n.y + n.h / 2 });
  const a = c(cur);
  let best: string | null = null, bestScore = Infinity;
  for (const n of layout.nodes) {
    if (n.id === from) continue;
    const b = c(n), dx = b.x - a.x, dy = b.y - a.y;
    const [along, across] = key === 'ArrowRight' ? [dx, dy] : key === 'ArrowLeft' ? [-dx, dy] : key === 'ArrowDown' ? [dy, dx] : key === 'ArrowUp' ? [-dy, dx] : [0, 0];
    if (along <= 0 || Math.abs(across) > along * 1.5 + 1) continue;
    const score = along + Math.abs(across) * 2;
    if (score < bestScore) { bestScore = score; best = n.id; }
  }
  return best;
}

export type FlowDiagramProps = {
  nodes: FlowNode[];
  edges: FlowEdge[];
  /** Accessible name of the diagram ("Sơ đồ quy trình …"). */
  label: string;
  direction?: LayoutDirection;
  selectedId?: string | null;
  /** Click / Enter / Space on a node. */
  onSelect?: (id: string) => void;
  /** Height class of the viewport (default h-[440px]). */
  heightClass?: string;
  legend?: boolean;
  className?: string;
};

export function FlowDiagram({ nodes, edges, label, direction = 'LR', selectedId, onSelect, heightClass = 'h-[440px]', legend = true, className }: FlowDiagramProps) {
  const { t } = useTranslation();
  const uid = useId().replace(/[^a-zA-Z0-9_-]/g, '');
  // Re-layout (and re-fit) only when the structure changes, not when states or labels do.
  const structure = `${nodes.map((n) => `${n.id}\u0001${n.lane ?? ''}`).join('\u0002')}#${edges.map((e) => `${e.from}\u0001${e.to}`).join('\u0002')}`;
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const layout = useMemo(() => layoutFlow(nodes.map((n) => ({ id: n.id, lane: n.lane })), edges, direction), [structure, direction]);
  const boxes = useMemo(() => new Map(layout.nodes.map((n) => [n.id, n])), [layout]);
  const states = useMemo(() => new Map(nodes.map((n) => [n.id, n.state])), [nodes]);

  // Viewport size (ResizeObserver when available; jsdom falls back to 800×440).
  const host = useRef<HTMLDivElement>(null);
  const [size, setSize] = useState({ w: 800, h: 440 });
  useEffect(() => {
    const el = host.current;
    if (!el) return;
    const read = () => { if (el.clientWidth > 0 && el.clientHeight > 0) setSize({ w: el.clientWidth, h: el.clientHeight }); };
    read();
    if (typeof ResizeObserver === 'undefined') return;
    const ro = new ResizeObserver(read);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  const [view, setView] = useState({ k: 1, x: 0, y: 0 });
  const fit = useCallback(() => {
    const k = clamp(Math.min(size.w / layout.width, size.h / layout.height, 1.1));
    setView({ k, x: (size.w - layout.width * k) / 2, y: (size.h - layout.height * k) / 2 });
  }, [size, layout]);
  useEffect(() => { fit(); }, [fit]);
  const zoomAt = useCallback((factor: number, cx = size.w / 2, cy = size.h / 2) => {
    setView((v) => {
      const k = clamp(v.k * factor);
      return { k, x: cx - (cx - v.x) * (k / v.k), y: cy - (cy - v.y) * (k / v.k) };
    });
  }, [size]);
  const actual = useCallback(() => setView((v) => {
    const cx = size.w / 2, cy = size.h / 2;
    return { k: 1, x: cx - (cx - v.x) / v.k, y: cy - (cy - v.y) / v.k };
  }), [size]);

  // Ctrl/⌘ + wheel (and trackpad pinch, which the browser reports as ctrl+wheel) zooms; a plain wheel scrolls the page.
  useEffect(() => {
    const el = host.current;
    if (!el) return;
    const onWheel = (e: WheelEvent) => {
      if (!e.ctrlKey && !e.metaKey) return;
      e.preventDefault();
      const r = el.getBoundingClientRect();
      zoomAt(Math.exp(-e.deltaY * 0.002), e.clientX - r.left, e.clientY - r.top);
    };
    el.addEventListener('wheel', onWheel, { passive: false });
    return () => el.removeEventListener('wheel', onWheel);
  }, [zoomAt]);

  // Drag to pan (mouse, pen, one finger); two fingers pinch-zoom.
  const pointers = useRef(new Map<number, { x: number; y: number }>());
  const onPointerDown = (e: ReactPointerEvent<SVGSVGElement>) => {
    if ((e.target as Element).closest?.('[data-flow-node]')) return;
    pointers.current.set(e.pointerId, { x: e.clientX, y: e.clientY });
    (e.currentTarget as Element).setPointerCapture?.(e.pointerId);
  };
  const onPointerMove = (e: ReactPointerEvent<SVGSVGElement>) => {
    const prev = pointers.current.get(e.pointerId);
    if (!prev) return;
    const all = [...pointers.current.entries()];
    if (all.length >= 2) {
      const other = all.find(([id]) => id !== e.pointerId)![1];
      const before = Math.hypot(prev.x - other.x, prev.y - other.y), after = Math.hypot(e.clientX - other.x, e.clientY - other.y);
      const r = host.current?.getBoundingClientRect();
      if (before > 0) zoomAt(after / before, (e.clientX + other.x) / 2 - (r?.left ?? 0), (e.clientY + other.y) / 2 - (r?.top ?? 0));
    } else {
      const dx = e.clientX - prev.x, dy = e.clientY - prev.y;
      setView((v) => ({ ...v, x: v.x + dx, y: v.y + dy }));
    }
    pointers.current.set(e.pointerId, { x: e.clientX, y: e.clientY });
  };
  const onPointerUp = (e: ReactPointerEvent<SVGSVGElement>) => { pointers.current.delete(e.pointerId); };

  // Keyboard: roving tab stop (selected node, else the first), arrows move spatially, Enter / Space select.
  const [focused, setFocused] = useState<string | null>(null);
  const [tabStop, setTabStop] = useState<string | null>(null);
  const svg = useRef<SVGSVGElement>(null);
  const tabbableId = (selectedId && boxes.has(selectedId) ? selectedId : null) ?? (tabStop && boxes.has(tabStop) ? tabStop : null) ?? layout.nodes[0]?.id ?? null;
  const ensureVisible = useCallback((id: string) => {
    const b = boxes.get(id);
    if (!b) return;
    setView((v) => {
      const left = v.x + b.x * v.k, top = v.y + b.y * v.k, right = left + b.w * v.k, bottom = top + b.h * v.k;
      if (left >= 0 && top >= 0 && right <= size.w && bottom <= size.h) return v;
      return { ...v, x: size.w / 2 - (b.x + b.w / 2) * v.k, y: size.h / 2 - (b.y + b.h / 2) * v.k };
    });
  }, [boxes, size]);
  const focusNode = useCallback((id: string) => {
    setTabStop(id);
    Array.from(svg.current?.querySelectorAll<SVGGElement>('[data-flow-node]') ?? []).find((g) => g.getAttribute('data-flow-node') === id)?.focus();
  }, []);
  const onNodeKey = useCallback((e: KeyboardEvent<SVGGElement>, id: string) => {
    if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); e.stopPropagation(); onSelect?.(id); return; }
    let next: string | null = null;
    if (e.key.startsWith('Arrow')) next = spatialNext(layout, id, e.key);
    else if (e.key === 'Home') next = layout.nodes[0]?.id ?? null;
    else if (e.key === 'End') next = layout.nodes[layout.nodes.length - 1]?.id ?? null;
    else return;
    e.preventDefault();
    e.stopPropagation();
    if (next) focusNode(next);
  }, [layout, onSelect, focusNode]);
  const onNodeFocus = useCallback((id: string) => { setFocused(id); setTabStop(id); ensureVisible(id); }, [ensureVisible]);
  const onNodeBlur = useCallback(() => setFocused(null), []);
  const onActivate = useCallback((id: string) => { setTabStop(id); onSelect?.(id); }, [onSelect]);
  const onHostKey = (e: KeyboardEvent<HTMLDivElement>) => {
    if ((e.target as HTMLElement).closest?.('button')) return;
    if (e.key === '+' || e.key === '=') { e.preventDefault(); zoomAt(1.2); }
    else if (e.key === '-' || e.key === '_') { e.preventDefault(); zoomAt(1 / 1.2); }
    else if (e.key === '0') { e.preventDefault(); fit(); }
  };

  const kindLabel = (k: StepKind) => t(`processes.kind.${k}`);
  const stateLabel = (s: StepState) => t(`processes.state.${s}`);
  const ariaFor = (n: FlowNode) => [
    n.label, t('processes.flow.ariaKind', { kind: kindLabel(n.kind) }),
    n.state ? t('processes.flow.ariaState', { state: stateLabel(n.state) }) : null,
    n.lane ? t('processes.flow.ariaLane', { lane: n.lane }) : null,
    n.optional ? t('processes.necessity.optional') : null,
  ].filter(Boolean).join('. ');
  const hintId = `${uid}-hint`;
  const done = (id: string) => states.get(id) === 'done';

  return (
    <div className={cx('flex flex-col gap-2', className)}>
      <div ref={host} className={cx('relative overflow-hidden rounded-lg border border-line bg-canvas', heightClass)} onKeyDown={onHostKey}>
        <div role="toolbar" aria-label={t('processes.flow.toolbar')}
          className="absolute right-2 top-2 z-10 flex items-center gap-0.5 rounded-lg border border-line bg-surface-elevated/90 p-0.5 shadow-card backdrop-blur">
          {[
            { label: t('processes.flow.zoomIn'), icon: Plus, run: () => zoomAt(1.2) },
            { label: t('processes.flow.zoomOut'), icon: Minus, run: () => zoomAt(1 / 1.2) },
            { label: t('processes.flow.fit'), icon: Maximize, run: fit },
            { label: t('processes.flow.actual'), icon: Scan, run: actual },
          ].map((b) => (
            <button key={b.label} type="button" aria-label={b.label} title={b.label} onClick={b.run}
              className={cx('flex h-8 w-8 items-center justify-center rounded-md text-ink-muted hover:bg-surface-2 hover:text-ink', focusRing)}>
              <b.icon className="h-4 w-4" aria-hidden />
            </button>
          ))}
          <span className="num min-w-[3rem] px-1 text-center text-caption text-ink-muted" aria-live="polite" data-testid="flow-zoom">
            {Math.round(view.k * 100)}%
          </span>
        </div>
        <p id={hintId} className="sr-only">{t('processes.flow.hint')}</p>
        <svg ref={svg} role="group" aria-label={label} aria-describedby={hintId} width="100%" height="100%"
          className="block cursor-grab touch-none select-none active:cursor-grabbing"
          onPointerDown={onPointerDown} onPointerMove={onPointerMove} onPointerUp={onPointerUp} onPointerCancel={onPointerUp}>
          <defs>
            {EDGE_KINDS.map((k) => (
              <marker key={k} id={`${uid}-arrow-${k}`} viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
                <path d="M0,0 L10,5 L0,10 z" className={EDGE_CLS[k].head} />
              </marker>
            ))}
            <marker id={`${uid}-arrow-done`} viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
              <path d="M0,0 L10,5 L0,10 z" className="fill-success" />
            </marker>
          </defs>
          <g data-flow-viewport transform={`translate(${view.x},${view.y}) scale(${view.k})`}>
            {layout.lanes.map((l, i) => (
              <g key={`${l.name}-${i}`} aria-hidden>
                <rect x={l.x} y={l.y} width={l.w} height={l.h} className={cx(i % 2 === 0 ? 'fill-surface' : 'fill-surface-2', 'stroke-line')} strokeWidth={1} />
                {layout.direction === 'LR'
                  ? <text x={14} y={l.y + l.h / 2} dominantBaseline="middle" className="fill-ink-muted text-[12px] font-semibold">{wrapLabel(l.name || t('processes.flow.noLane'), 14, 1)[0]}</text>
                  : <text x={l.x + l.w / 2} y={16} textAnchor="middle" className="fill-ink-muted text-[12px] font-semibold">{wrapLabel(l.name || t('processes.flow.noLane'), 24, 1)[0]}</text>}
              </g>
            ))}
            {layout.edges.map((e, i) => {
              const src = edges.find((x) => x.from === e.from && x.to === e.to);
              const kind = src?.kind ?? 'normal';
              const passed = done(e.from) && (done(e.to) || states.get(e.to) === 'current');
              const s = EDGE_CLS[kind];
              return (
                <g key={`${e.from}-${e.to}-${i}`} aria-hidden data-flow-edge={`${e.from}->${e.to}`}>
                  <path d={e.path} className={cx('fill-none', passed ? 'stroke-success' : s.line)} strokeWidth={passed ? 2.25 : s.width}
                    strokeDasharray={s.dash} strokeLinecap="round" markerEnd={`url(#${uid}-arrow-${passed ? 'done' : kind})`} />
                  {src?.label && (
                    <text x={e.labelX} y={e.labelY - 4} textAnchor="middle" paintOrder="stroke" strokeWidth={4} strokeLinejoin="round"
                      className="fill-ink-muted stroke-canvas text-[11px]">{wrapLabel(src.label, 26, 1)[0]}</text>
                  )}
                </g>
              );
            })}
            {nodes.map((n) => {
              const box = boxes.get(n.id);
              if (!box) return null;
              return (
                <NodeView key={n.id} node={n} box={box} selected={selectedId === n.id} focused={focused === n.id} tabbable={tabbableId === n.id}
                  ariaLabel={ariaFor(n)} kindLabel={n.caption ? '' : kindLabel(n.kind)} onActivate={onActivate} onKey={onNodeKey}
                  onFocus={onNodeFocus} onBlur={onNodeBlur} />
              );
            })}
          </g>
        </svg>
      </div>
      <p className="text-caption text-ink-subtle" aria-hidden>{t('processes.flow.hint')}</p>
      {legend && <FlowLegend states={[...new Set(nodes.map((n) => n.state).filter((s): s is StepState => !!s))]} />}
    </div>
  );
}

/** Legend: the live states present (icon + text, never colour alone) and the meaning of shapes / edges. */
export function FlowLegend({ states }: { states: StepState[] }) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-wrap items-center gap-x-4 gap-y-1.5 text-caption text-ink-muted" aria-label={t('processes.flow.legend')} role="group">
      {states.map((s) => {
        const Icon = STATE_ICON[s];
        return (
          <span key={s} className={cx('inline-flex items-center gap-1 rounded-full border px-2 py-0.5', STATE_CLS[s].badge)}>
            <Icon className="h-3 w-3" aria-hidden />{t(`processes.state.${s}`)}
          </span>
        );
      })}
      <span className="inline-flex items-center gap-1"><GitBranch className="h-3 w-3" aria-hidden />{t('processes.flow.legendDecision')}</span>
      <span className="inline-flex items-center gap-1"><ShieldCheck className="h-3 w-3" aria-hidden />{t('processes.flow.legendApproval')}</span>
      <span className="inline-flex items-center gap-1"><SquarePlus className="h-3 w-3" aria-hidden />{t('processes.flow.legendSubprocess')}</span>
      <span className="inline-flex items-center gap-1"><Ban className="h-3 w-3" aria-hidden />{t('processes.flow.legendDashed')}</span>
    </div>
  );
}

export { NODE_H, NODE_W };
