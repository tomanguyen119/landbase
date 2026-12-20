import type { ReactNode } from 'react';
import { cx } from './utils';

/**
 * The actions of a screen on phones: a bar stuck to the bottom of the screen, above the shell's tab bar, with 44 px buttons that scroll
 * sideways when there are many. On tablet / desktop the page shows the same buttons in its PageHeader instead.
 * Promoted from modules/customer-service and modules/handover in wave 3 (a01-consolidation).
 */
export function ActionBar({ label, children, testId, className }: { label: string; children: ReactNode; testId?: string; className?: string }) {
  return (
    <div role="toolbar" aria-label={label} data-testid={testId}
      className={cx('sticky bottom-[calc(3.5rem+env(safe-area-inset-bottom))] z-20 -mx-4 mt-4 border-t border-line bg-surface/90 px-4 py-2 backdrop-blur-xl',
        'supports-[backdrop-filter]:bg-surface/75 [&_button]:min-h-11 [&_button]:shrink-0', className)}>
      <div className="flex gap-2 overflow-x-auto scrollbar-thin">{children}</div>
    </div>
  );
}
