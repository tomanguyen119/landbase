/**
 * Dashboard grid logic (ADR-077): 12 columns, rows of fixed height. Moving or resizing one widget keeps it where it was put and lets the others
 * fall up into the first free place below the ones already placed (vertical compaction), so widgets never overlap. Pure; unit-tested.
 */
export const COLS = 12, MAX_H = 12;
export type Box = { key: string; x: number; y: number; w: number; h: number };

export const overlaps = (a: Box, b: Box) => a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h;

const clamp = (b: Box): Box => {
  const w = Math.max(1, Math.min(COLS, b.w));
  return { ...b, w, h: Math.max(1, Math.min(MAX_H, b.h)), x: Math.max(0, Math.min(COLS - w, b.x)), y: Math.max(0, b.y) };
};

/** Places `fixed` (if any) first, exactly where it is; every other box in reading order at the lowest free row ≥ 0. */
export function compact(boxes: Box[], fixed?: string): Box[] {
  const placed: Box[] = [];
  const pinned = boxes.find((b) => b.key === fixed);
  if (pinned) placed.push(clamp(pinned));
  const rest = boxes.filter((b) => b.key !== fixed).map(clamp).sort((a, b) => a.y - b.y || a.x - b.x);
  for (const b of rest) {
    let y = 0;
    while (placed.some((p) => overlaps(p, { ...b, y }))) y++;
    placed.push({ ...b, y });
  }
  const order = new Map(boxes.map((b, i) => [b.key, i]));
  return placed.sort((a, b) => order.get(a.key)! - order.get(b.key)!);
}

export const move = (boxes: Box[], key: string, x: number, y: number) =>
  compact(boxes.map((b) => (b.key === key ? { ...b, x, y } : b)), key);
export const resize = (boxes: Box[], key: string, w: number, h: number) =>
  compact(boxes.map((b) => (b.key === key ? { ...b, w: Math.min(w, COLS - b.x), h } : b)), key);

/** Keyboard fallback: arrows move by one cell, Shift + arrows resize. Returns null for other keys. */
export function keyStep(boxes: Box[], key: string, k: string, shift: boolean): Box[] | null {
  const b = boxes.find((x) => x.key === key);
  if (!b) return null;
  const d = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[k];
  if (!d) return null;
  return shift ? resize(boxes, key, b.w + d[0]!, b.h + d[1]!) : move(boxes, key, b.x + d[0]!, b.y + d[1]!);
}

/** First row below everything: where a new widget goes. */
export const bottom = (boxes: Box[]) => boxes.reduce((m, b) => Math.max(m, b.y + b.h), 0);

/** Reading order for the one-column (narrow screen) flow. */
export const flow = <T extends Box>(boxes: T[]) => [...boxes].sort((a, b) => a.y - b.y || a.x - b.x);
