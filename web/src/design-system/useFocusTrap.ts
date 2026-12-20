import { useEffect, useRef, type RefObject } from 'react';
import { focusables } from './utils';

/**
 * Modal focus management (ADR-108): on open, focus moves to the first field (or `initialFocus`) inside `ref`; Tab / Shift+Tab cycle inside;
 * Esc calls `onEscape`; on close, focus returns to the element that had it. Only the top-most open trap reacts to keys.
 */
const stack: symbol[] = [];

export function useFocusTrap(ref: RefObject<HTMLElement>, active: boolean, onEscape?: () => void, initialFocus?: RefObject<HTMLElement>, trap = true) {
  const esc = useRef(onEscape);
  esc.current = onEscape;
  useEffect(() => {
    if (!active) return;
    const id = Symbol('trap');
    stack.push(id);
    const opener = document.activeElement as HTMLElement | null;
    const root = ref.current;
    const target = initialFocus?.current ?? root?.querySelector<HTMLElement>('input, select, textarea') ?? focusables(root)[0] ?? root;
    target?.focus?.();
    const onKey = (e: KeyboardEvent) => {
      if (stack[stack.length - 1] !== id) return;
      if (e.key === 'Escape') {
        if (esc.current) { e.stopPropagation(); esc.current(); }
        return;
      }
      if (!trap || e.key !== 'Tab' || !ref.current) return;
      const items = focusables(ref.current);
      if (items.length === 0) { e.preventDefault(); return; }
      const first = items[0]!, last = items[items.length - 1]!;
      const current = document.activeElement;
      if (e.shiftKey && (current === first || !ref.current.contains(current))) { e.preventDefault(); last.focus(); }
      else if (!e.shiftKey && (current === last || !ref.current.contains(current))) { e.preventDefault(); first.focus(); }
    };
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
      const i = stack.indexOf(id);
      if (i >= 0) stack.splice(i, 1);
      opener?.focus?.();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [active, trap]);
}

/** Closes something when a pointer goes down outside all of `refs`. */
export function useOutsidePointer(refs: Array<RefObject<HTMLElement>>, active: boolean, onOutside: () => void) {
  const cb = useRef(onOutside);
  cb.current = onOutside;
  useEffect(() => {
    if (!active) return;
    const onDown = (e: PointerEvent | MouseEvent) => {
      const t = e.target as Node | null;
      if (refs.some((r) => r.current && t && r.current.contains(t))) return;
      cb.current();
    };
    document.addEventListener('mousedown', onDown);
    return () => document.removeEventListener('mousedown', onDown);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [active]);
}
