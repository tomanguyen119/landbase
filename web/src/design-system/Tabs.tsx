import { useId, useRef, type ReactNode } from 'react';
import { rovingIndex } from './roving';
import { cx, focusRing } from './utils';

export type TabItem<K extends string = string> = { id: K; label: ReactNode; badge?: ReactNode; disabled?: boolean };

/**
 * Tabs (WAI-ARIA tabs, automatic activation): ←/→ move and select, Home / End jump; only the selected tab is in the Tab order.
 * Renders the tab list and one panel holding `children` (the content of the selected tab).
 */
export function Tabs<K extends string>({ items, value, onChange, label, children, variant = 'line', className }: {
  items: TabItem<K>[]; value: K; onChange: (id: K) => void;
  /** Accessible name of the tab list. */
  label: string;
  children?: ReactNode;
  variant?: 'line' | 'pill';
  className?: string;
}) {
  const base = useId();
  const refs = useRef<Array<HTMLButtonElement | null>>([]);
  const current = Math.max(0, items.findIndex((t) => t.id === value));
  const tabId = (id: K) => `${base}-tab-${id}`;
  const panelId = (id: K) => `${base}-panel-${id}`;
  return (
    <div className={className}>
      <div role="tablist" aria-label={label}
        className={cx('flex items-center gap-1 overflow-x-auto scrollbar-thin', variant === 'line' ? 'border-b border-line' : 'rounded-md bg-surface-2 p-0.5')}
        onKeyDown={(e) => {
          const i = rovingIndex(e, current, items.map((t) => !!t.disabled));
          if (i === null) return;
          e.preventDefault();
          onChange(items[i]!.id);
          refs.current[i]?.focus();
        }}>
        {items.map((t, i) => {
          const selected = t.id === value;
          return (
            <button key={t.id} ref={(el) => { refs.current[i] = el; }} type="button" role="tab" id={tabId(t.id)} aria-selected={selected}
              aria-controls={panelId(t.id)} tabIndex={selected ? 0 : -1} disabled={t.disabled} onClick={() => onChange(t.id)}
              className={cx('inline-flex shrink-0 items-center gap-1.5 whitespace-nowrap text-sm font-medium transition-colors duration-fast ease-standard disabled:opacity-50',
                focusRing,
                variant === 'line'
                  ? cx('-mb-px border-b-2 px-3 py-2', selected ? 'border-primary text-ink' : 'border-transparent text-ink-muted hover:text-ink')
                  : cx('rounded-sm px-3 py-1', selected ? 'bg-surface-elevated text-ink shadow-card' : 'text-ink-muted hover:text-ink'))}>
              {t.label}
              {t.badge !== undefined && <span className="num rounded-full bg-surface-2 px-1.5 text-footnote text-ink-muted">{t.badge}</span>}
            </button>
          );
        })}
      </div>
      {children !== undefined && (
        <div role="tabpanel" id={panelId(value)} aria-labelledby={tabId(value)} tabIndex={0} className="pt-4 focus-visible:outline-none">
          {children}
        </div>
      )}
    </div>
  );
}
