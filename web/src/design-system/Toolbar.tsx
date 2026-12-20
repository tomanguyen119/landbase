import type { ReactNode } from 'react';
import { focusables, cx } from './utils';

/**
 * Toolbar (WAI-ARIA toolbar): a row of related controls – map tools, table bulk actions, view switches. ←/→ move focus between its controls,
 * Home / End jump to the ends. Group with ToolbarSeparator.
 */
export function Toolbar({ label, children, className, variant = 'plain' }: { label: string; children: ReactNode; className?: string; variant?: 'plain' | 'floating' }) {
  return (
    <div role="toolbar" aria-label={label} aria-orientation="horizontal"
      className={cx('flex flex-wrap items-center gap-1', variant === 'floating' && 'glass rounded-lg border border-line p-1 shadow-popover', className)}
      onKeyDown={(e) => {
        if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(e.key)) return;
        const t = e.target as HTMLElement;
        if (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT') return;
        const items = focusables(e.currentTarget);
        const i = items.indexOf(t);
        if (i < 0) return;
        e.preventDefault();
        const n = items.length;
        const j = e.key === 'Home' ? 0 : e.key === 'End' ? n - 1 : (i + (e.key === 'ArrowRight' ? 1 : -1) + n) % n;
        items[j]?.focus();
      }}>
      {children}
    </div>
  );
}

export function ToolbarSeparator() {
  return <span role="separator" aria-orientation="vertical" className="mx-1 h-5 w-px bg-line" />;
}
