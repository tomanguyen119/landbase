import type { KeyboardEvent } from 'react';

/** Next enabled index for arrow / Home / End keys in a one-dimensional group (wraps). Returns null for other keys. */
export function rovingIndex(e: KeyboardEvent, current: number, disabled: boolean[], orientation: 'horizontal' | 'vertical' = 'horizontal'): number | null {
  const n = disabled.length;
  if (n === 0) return null;
  const next = orientation === 'horizontal' ? ['ArrowRight'] : ['ArrowDown'];
  const prev = orientation === 'horizontal' ? ['ArrowLeft'] : ['ArrowUp'];
  const step = (from: number, d: number) => {
    let i = from;
    for (let k = 0; k < n; k++) {
      i = (i + d + n) % n;
      if (!disabled[i]) return i;
    }
    return from;
  };
  if (next.includes(e.key)) return step(current, 1);
  if (prev.includes(e.key)) return step(current, -1);
  if (e.key === 'Home') return step(-1, 1);
  if (e.key === 'End') return step(n, -1);
  return null;
}
