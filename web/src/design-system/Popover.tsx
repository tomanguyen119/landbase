import { cloneElement, useId, useRef, useState, type ReactElement, type ReactNode } from 'react';
import { useOutsidePointer } from './useFocusTrap';
import { cx } from './utils';

type TriggerProps = { onClick?: (e: unknown) => void; 'aria-expanded'?: boolean; 'aria-controls'?: string; 'aria-haspopup'?: 'dialog' };

/**
 * Popover: a small non-modal panel anchored to its trigger (filters, quick settings, column chooser). Click toggles; Esc and a click outside
 * close it and focus returns to the trigger. Controlled (open / onOpenChange) or uncontrolled.
 */
export function Popover({ trigger, children, label, align = 'start', side = 'bottom', open: openProp, onOpenChange, className }: {
  trigger: ReactElement<TriggerProps>;
  children: ReactNode | ((close: () => void) => ReactNode);
  /** Accessible name of the panel. */
  label: string;
  align?: 'start' | 'end';
  side?: 'bottom' | 'top';
  open?: boolean;
  onOpenChange?: (open: boolean) => void;
  className?: string;
}) {
  const [inner, setInner] = useState(false);
  const open = openProp ?? inner;
  const id = useId();
  const wrap = useRef<HTMLSpanElement>(null);
  const panel = useRef<HTMLDivElement>(null);
  const set = (v: boolean) => { if (openProp === undefined) setInner(v); onOpenChange?.(v); };
  const close = () => {
    set(false);
    wrap.current?.querySelector<HTMLElement>('[aria-haspopup]')?.focus();
  };
  useOutsidePointer([wrap], open, () => set(false));
  const t = cloneElement(trigger, {
    'aria-expanded': open,
    'aria-controls': open ? id : undefined,
    'aria-haspopup': 'dialog',
    onClick: (e: unknown) => { trigger.props.onClick?.(e); set(!open); },
  });
  return (
    <span ref={wrap} className="relative inline-flex"
      onKeyDown={(e) => { if (e.key === 'Escape' && open) { e.stopPropagation(); close(); } }}>
      {t}
      {open && (
        <div ref={panel} id={id} role="dialog" aria-label={label}
          className={cx('absolute z-popover min-w-[12rem] max-w-[min(24rem,calc(100vw-2rem))] rounded-md border border-line bg-surface-elevated p-3 text-sm text-ink shadow-popover motion-safe:animate-scale-in',
            side === 'bottom' ? 'top-full mt-1.5' : 'bottom-full mb-1.5', align === 'start' ? 'left-0' : 'right-0', className)}>
          {typeof children === 'function' ? children(close) : children}
        </div>
      )}
    </span>
  );
}
