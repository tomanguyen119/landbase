import { cloneElement, useEffect, useId, useRef, useState, type ReactElement } from 'react';
import { cx } from './utils';

type ChildProps = {
  'aria-describedby'?: string;
  onMouseEnter?: (e: unknown) => void; onMouseLeave?: (e: unknown) => void; onFocus?: (e: unknown) => void; onBlur?: (e: unknown) => void;
};

/**
 * Tooltip: a short supplementary text for a control, on hover (after a short delay) and on keyboard focus; Esc hides it. The text is
 * linked with aria-describedby – never put essential information only in a tooltip (touch screens cannot hover).
 */
export function Tooltip({ content, children, side = 'top', delay = 300 }: { content: string; children: ReactElement<ChildProps>; side?: 'top' | 'bottom'; delay?: number }) {
  const [open, setOpen] = useState(false);
  const id = useId();
  const timer = useRef<ReturnType<typeof setTimeout>>();
  useEffect(() => () => clearTimeout(timer.current), []);
  useEffect(() => {
    if (!open) return;
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && setOpen(false);
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [open]);
  const show = (now: boolean) => { clearTimeout(timer.current); if (now) setOpen(true); else timer.current = setTimeout(() => setOpen(true), delay); };
  const hide = () => { clearTimeout(timer.current); setOpen(false); };
  const p = children.props;
  const child = cloneElement(children, {
    'aria-describedby': cx(p['aria-describedby'], id) || undefined,
    onMouseEnter: (e: unknown) => { p.onMouseEnter?.(e); show(false); },
    onMouseLeave: (e: unknown) => { p.onMouseLeave?.(e); hide(); },
    onFocus: (e: unknown) => { p.onFocus?.(e); show(true); },
    onBlur: (e: unknown) => { p.onBlur?.(e); hide(); },
  });
  return (
    <span className="relative inline-flex">
      {child}
      <span id={id} role="tooltip" hidden={!open}
        className={cx('pointer-events-none absolute left-1/2 z-popover w-max max-w-[16rem] -translate-x-1/2 rounded-sm bg-navy px-2 py-1 text-caption text-on-navy shadow-popover',
          side === 'top' ? 'bottom-full mb-1.5' : 'top-full mt-1.5')}>
        {content}
      </span>
    </span>
  );
}
