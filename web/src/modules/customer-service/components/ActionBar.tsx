import type { ReactNode } from 'react';
import { cx } from '../../../design-system';

/**
 * Sticky bottom action bar for phones (wave 2, mobile), above the shell's tab bar; 44 px buttons that scroll sideways when there are many.
 * Same component as handover/components/FieldKit ActionBar (web modules do not import each other) – both proposed for promotion.
 */
export function ActionBar({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div role="toolbar" aria-label={label} data-testid="cs-action-bar"
      className={cx('sticky bottom-[calc(3.5rem+env(safe-area-inset-bottom))] z-20 -mx-4 mt-4 border-t border-line bg-surface/90 px-4 py-2 backdrop-blur-xl',
        'supports-[backdrop-filter]:bg-surface/75 [&_button]:min-h-11 [&_button]:shrink-0')}>
      <div className="flex gap-2 overflow-x-auto scrollbar-thin">{children}</div>
    </div>
  );
}
