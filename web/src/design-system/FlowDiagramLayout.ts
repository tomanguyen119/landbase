/**
 * Automatic layered layout for FlowDiagram (ADR-121): a small Sugiyama-style layout without a dependency.
 * 1. cycles are broken (DFS back edges are ignored for ranking, still drawn);
 * 2. rank = longest path from a source (left→right columns, or top→down rows);
 * 3. optional swim lanes: one band per lane, in order of first appearance;
 * 4. inside a (lane, rank) cell nodes are ordered by barycentre sweeps to reduce crossings.
 * Every node gets its own grid slot, so nodes never overlap. Pure function – unit tested, fast for a few hundred nodes.
 */

export type LayoutDirection = 'LR' | 'TB';

export interface LayoutNodeInput { id: string; lane?: string }
export interface LayoutEdgeInput { from: string; to: string }

export interface LayoutNode { id: string; x: number; y: number; w: number; h: number; rank: number; lane: number }
export interface LayoutLane { name: string; x: number; y: number; w: number; h: number }
export interface LayoutEdge { from: string; to: string; back: boolean; path: string; labelX: number; labelY: number }
export interface FlowLayout {
  nodes: LayoutNode[];
  edges: LayoutEdge[];
  lanes: LayoutLane[];
  width: number;
  height: number;
  direction: LayoutDirection;
}

export const NODE_W = 184;
export const NODE_H = 68;
const GAP_RANK = 64; // between columns (LR) / rows (TB)
const GAP_CROSS = 28; // between nodes of the same rank
const LANE_HEAD = 120; // lane title area (LR: left column; TB: top row)
const PAD = 24;

export function layoutFlow(nodesIn: LayoutNodeInput[], edgesIn: LayoutEdgeInput[], direction: LayoutDirection = 'LR'): FlowLayout {
  const ids = nodesIn.map((n) => n.id);
  const index = new Map(ids.map((id, i) => [id, i]));
  const edges = edgesIn.filter((e) => index.has(e.from) && index.has(e.to) && e.from !== e.to);

  // 1. Back edges (cycles) are ignored for ranking.
  const back = backEdgeKeys(ids, edges);
  const forward = edges.filter((e) => !back.has(`${e.from}\u0000${e.to}`));

  // 2. Longest-path ranks over the acyclic edges (Kahn).
  const rank = new Map<string, number>(ids.map((id) => [id, 0]));
  const indeg = new Map<string, number>(ids.map((id) => [id, 0]));
  const fOut = new Map<string, string[]>(ids.map((id) => [id, []]));
  const fIn = new Map<string, string[]>(ids.map((id) => [id, []]));
  for (const e of forward) { fOut.get(e.from)!.push(e.to); fIn.get(e.to)!.push(e.from); indeg.set(e.to, indeg.get(e.to)! + 1); }
  const queue = ids.filter((id) => indeg.get(id) === 0);
  for (let q = 0; q < queue.length; q++) {
    const id = queue[q]!;
    for (const to of fOut.get(id)!) {
      rank.set(to, Math.max(rank.get(to)!, rank.get(id)! + 1));
      indeg.set(to, indeg.get(to)! - 1);
      if (indeg.get(to) === 0) queue.push(to);
    }
  }

  // 3. Lanes in order of first appearance; nodes without a lane share an unnamed lane.
  const laneNames: string[] = [];
  const laneOf = new Map<string, number>();
  const hasLanes = nodesIn.some((n) => n.lane);
  for (const n of nodesIn) {
    const name = hasLanes ? (n.lane ?? '') : '';
    let li = laneNames.indexOf(name);
    if (li < 0) { li = laneNames.length; laneNames.push(name); }
    laneOf.set(n.id, li);
  }

  // 4. Cells (lane, rank) → ordered node ids; barycentre sweeps over a global "cross" coordinate.
  const maxRank = Math.max(0, ...ids.map((id) => rank.get(id)!));
  const cell = (lane: number, r: number) => `${lane}:${r}`;
  const cells = new Map<string, string[]>();
  for (const id of ids) {
    const k = cell(laneOf.get(id)!, rank.get(id)!);
    if (!cells.has(k)) cells.set(k, []);
    cells.get(k)!.push(id);
  }
  const laneSize = laneNames.map((_, li) => Math.max(1, ...Array.from({ length: maxRank + 1 }, (_, r) => cells.get(cell(li, r))?.length ?? 0)));
  const laneStart: number[] = [];
  laneSize.reduce((acc, s, i) => { laneStart[i] = acc; return acc + s; }, 0);
  const pos = new Map<string, number>();
  const assign = () => {
    for (const [k, list] of cells) {
      const li = Number(k.split(':')[0]);
      list.forEach((id, i) => pos.set(id, laneStart[li]! + i));
    }
  };
  assign();
  const bary = (id: string, neigh: Map<string, string[]>) => {
    const ns = neigh.get(id)!;
    return ns.length ? ns.reduce((s, n) => s + pos.get(n)!, 0) / ns.length : pos.get(id)!;
  };
  for (let sweep = 0; sweep < 4; sweep++) {
    const neigh = sweep % 2 === 0 ? fIn : fOut;
    const ranks = Array.from({ length: maxRank + 1 }, (_, r) => r);
    if (sweep % 2 === 1) ranks.reverse();
    for (const r of ranks) {
      for (let li = 0; li < laneNames.length; li++) {
        const list = cells.get(cell(li, r));
        if (!list || list.length < 2) continue;
        const b = new Map(list.map((id) => [id, bary(id, neigh)]));
        list.sort((a, c) => b.get(a)! - b.get(c)! || index.get(a)! - index.get(c)!);
        list.forEach((id, i) => pos.set(id, laneStart[li]! + i));
      }
    }
  }

  // 5. Coordinates. LR: rank → x, cross → y. TB: rank → y, cross → x.
  const head = hasLanes ? LANE_HEAD : 0;
  const rankStep = (direction === 'LR' ? NODE_W : NODE_H) + GAP_RANK;
  const crossStep = (direction === 'LR' ? NODE_H : NODE_W) + GAP_CROSS;
  const totalCross = laneSize.reduce((s, n) => s + n, 0);
  const rankExtent = PAD * 2 + head + (maxRank + 1) * rankStep - GAP_RANK;
  const crossExtent = PAD * 2 + totalCross * crossStep - GAP_CROSS;
  const nodes: LayoutNode[] = nodesIn.map((n) => {
    const r = rank.get(n.id)!, li = laneOf.get(n.id)!;
    const along = PAD + head + r * rankStep;
    const across = PAD + pos.get(n.id)! * crossStep;
    return direction === 'LR'
      ? { id: n.id, x: along, y: across, w: NODE_W, h: NODE_H, rank: r, lane: li }
      : { id: n.id, x: across, y: along, w: NODE_W, h: NODE_H, rank: r, lane: li };
  });
  const width = direction === 'LR' ? rankExtent : crossExtent;
  const height = direction === 'LR' ? crossExtent : rankExtent;
  const lanes: LayoutLane[] = hasLanes ? laneNames.map((name, li) => {
    const from = PAD + laneStart[li]! * crossStep - GAP_CROSS / 2;
    const size = laneSize[li]! * crossStep;
    return direction === 'LR' ? { name, x: 0, y: from, w: width, h: size } : { name, x: from, y: 0, w: size, h: height };
  }) : [];

  // 6. Edge paths (cubic Béziers). Back edges loop around the outside of the cross axis.
  const byId = new Map(nodes.map((n) => [n.id, n]));
  const laid: LayoutEdge[] = edges.map((e) => {
    const a = byId.get(e.from)!, b = byId.get(e.to)!;
    const isBack = back.has(`${e.from}\u0000${e.to}`);
    if (direction === 'LR') {
      if (!isBack) {
        const sx = a.x + a.w, sy = a.y + a.h / 2, tx = b.x, ty = b.y + b.h / 2;
        const dx = Math.max(32, (tx - sx) / 2);
        return { from: e.from, to: e.to, back: false, path: `M${sx},${sy} C${sx + dx},${sy} ${tx - dx},${ty} ${tx},${ty}`, labelX: (sx + tx) / 2, labelY: (sy + ty) / 2 };
      }
      const sx = a.x + a.w / 2, sy = a.y + a.h, tx = b.x + b.w / 2, ty = b.y + b.h;
      const dip = Math.max(sy, ty) + 40;
      return { from: e.from, to: e.to, back: true, path: `M${sx},${sy} C${sx},${dip} ${tx},${dip} ${tx},${ty}`, labelX: (sx + tx) / 2, labelY: dip - 10 };
    }
    if (!isBack) {
      const sx = a.x + a.w / 2, sy = a.y + a.h, tx = b.x + b.w / 2, ty = b.y;
      const dy = Math.max(28, (ty - sy) / 2);
      return { from: e.from, to: e.to, back: false, path: `M${sx},${sy} C${sx},${sy + dy} ${tx},${ty - dy} ${tx},${ty}`, labelX: (sx + tx) / 2, labelY: (sy + ty) / 2 };
    }
    const sx = a.x + a.w, sy = a.y + a.h / 2, tx = b.x + b.w, ty = b.y + b.h / 2;
    const bulge = Math.max(sx, tx) + 40;
    return { from: e.from, to: e.to, back: true, path: `M${sx},${sy} C${bulge},${sy} ${bulge},${ty} ${tx},${ty}`, labelX: bulge - 10, labelY: (sy + ty) / 2 };
  });

  // Back edges dip below the last row / beyond the last column: grow the canvas.
  const extra = laid.some((e) => e.back) ? 48 : 0;
  return {
    nodes, edges: laid, lanes, direction,
    width: direction === 'TB' ? width + extra : width,
    height: direction === 'LR' ? height + extra : height,
  };
}

/** Steps in reading order (rank, then cross position) – used for the textual step list next to a diagram. */
export function readingOrder(layout: FlowLayout): string[] {
  return [...layout.nodes].sort((a, b) => a.rank - b.rank || (layout.direction === 'LR' ? a.y - b.y : a.x - b.x)).map((n) => n.id);
}

/** Do two axis-aligned boxes overlap (touching edges do not count)? */
export const overlaps = (a: { x: number; y: number; w: number; h: number }, b: { x: number; y: number; w: number; h: number }) =>
  a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h;

/**
 * Back edges ("from\u0000to" keys) found by an iterative DFS from the sources (nodes without incoming edges), then from any unvisited node.
 * Removing them leaves an acyclic graph; used by the layout and by the live state inference (loops such as "thiếu hồ sơ → báo giá lại").
 */
export function backEdgeKeys(ids: string[], edges: LayoutEdgeInput[]): Set<string> {
  const out = new Map<string, string[]>(ids.map((id) => [id, []]));
  const hasIn = new Set<string>();
  for (const e of edges) if (out.has(e.from) && out.has(e.to)) { out.get(e.from)!.push(e.to); hasIn.add(e.to); }
  const back = new Set<string>();
  const state = new Map<string, 0 | 1 | 2>(); // 0 new, 1 on stack, 2 done
  const dfs = (root: string) => {
    const stack: Array<[string, number]> = [[root, 0]];
    state.set(root, 1);
    while (stack.length) {
      const top = stack[stack.length - 1]!;
      const [node, i] = top;
      const next = out.get(node)!;
      if (i < next.length) {
        top[1] = i + 1;
        const to = next[i]!;
        const st = state.get(to) ?? 0;
        if (st === 1) back.add(`${node}\u0000${to}`);
        else if (st === 0) { state.set(to, 1); stack.push([to, 0]); }
      } else { state.set(node, 2); stack.pop(); }
    }
  };
  for (const id of ids) if (!hasIn.has(id) && !state.get(id)) dfs(id);
  for (const id of ids) if (!state.get(id)) dfs(id);
  return back;
}
