import { useRef, type ReactNode } from 'react';
import { rovingIndex } from './roving';
import { cx, focusRing } from './utils';

export type Segment<V extends string> = { value: V; label: ReactNode; icon?: ReactNode; disabled?: boolean; /** Name when the label is only an icon. */ ariaLabel?: string };

/** Segmented control (radio group): one of 2–5 options, ←/→ move and select; only the checked option is in the Tab order. */
export function SegmentedControl<V extends string>({ options, value, onChange, label, size = 'md', className, fullWidth }: {
  options: Segment<V>[]; value: V; onChange: (v: V) => void; label: string; size?: 'sm' | 'md'; className?: string; fullWidth?: boolean;
}) {
  const refs = useRef<Array<HTMLButtonElement | null>>([]);
  const current = Math.max(0, options.findIndex((o) => o.value === value));
  return (
    <div role="radiogroup" aria-label={label}
      className={cx('inline-flex items-center gap-0.5 rounded-md bg-surface-2 p-0.5', fullWidth && 'flex w-full', className)}
      onKeyDown={(e) => {
        const i = rovingIndex(e, current, options.map((o) => !!o.disabled));
        if (i === null) return;
        e.preventDefault();
        onChange(options[i]!.value);
        refs.current[i]?.focus();
      }}>
      {options.map((o, i) => {
        const checked = o.value === value;
        return (
          <button key={o.value} ref={(el) => { refs.current[i] = el; }} type="button" role="radio" aria-checked={checked} aria-label={o.ariaLabel}
            tabIndex={checked ? 0 : -1} disabled={o.disabled} onClick={() => onChange(o.value)}
            className={cx('inline-flex items-center justify-center gap-1.5 whitespace-nowrap rounded-sm font-medium transition-all duration-fast ease-standard disabled:opacity-50',
              focusRing, fullWidth && 'flex-1',
              size === 'sm' ? 'px-2 py-0.5 text-caption' : 'px-3 py-1 text-sm',
              checked ? 'bg-surface-elevated text-ink shadow-card' : 'text-ink-muted hover:text-ink')}>
            {o.icon && <span aria-hidden className="inline-flex [&>svg]:h-3.5 [&>svg]:w-3.5">{o.icon}</span>}
            {o.label}
          </button>
        );
      })}
    </div>
  );
}
