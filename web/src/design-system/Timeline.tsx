import type { ReactNode } from 'react';
import { EmptyState } from './Feedback';
import { cx } from './utils';

/** `default` (ui-polish API) is an alias of `primary`. */
export type TimelineTone = 'neutral' | 'primary' | 'success' | 'warning' | 'danger' | 'info' | 'default';

/** One step of a history. Every value comes from the caller's data; the timeline formats nothing and invents nothing. */
export type TimelineItem = {
  key: string | number;
  /** What happened (a label, or status badges "from → to"). */
  title: ReactNode;
  /** Caption line: when (a <time>, already formatted), who, source record. */
  meta?: ReactNode;
  /** Extra text under the step (reason, note). */
  body?: ReactNode;
  /** Quoted note (approval comment, reason) in a soft box under the step (ui-polish 2026-12). */
  note?: ReactNode;
  /** Right-aligned slot next to the title (status badge). */
  aside?: ReactNode;
  tone?: TimelineTone;
  /** Icon inside the marker (variant "icon"). */
  icon?: ReactNode;
};

const dotTone: Record<TimelineTone, string> = {
  neutral: 'bg-ink-subtle', primary: 'bg-primary', default: 'bg-primary', success: 'bg-success', warning: 'bg-warning', danger: 'bg-danger', info: 'bg-info',
};
const iconTone: Record<TimelineTone, string> = {
  neutral: 'bg-surface-2 text-ink-muted border-line',
  primary: 'bg-primary-soft text-primary-dark border-primary/20 dark:text-ink',
  default: 'bg-primary-soft text-primary-dark border-primary/20 dark:text-ink',
  success: 'bg-success-soft text-success-fg border-success/20',
  warning: 'bg-warning-soft text-warning-fg border-warning/25',
  danger: 'bg-danger-soft text-danger-fg border-danger/20',
  info: 'bg-info-soft text-info-fg border-info/20',
};

/**
 * Vertical history (status changes, milestones, approval trail), oldest first unless the caller sorts otherwise.
 * "dot": a small marker per step (dense histories); "icon": a round marker with the item's icon (milestones).
 * Promoted in wave 3 (a01-consolidation) from the legal document timeline, the sales transaction timeline, the contract trail and the project phases.
 */
export function Timeline({ items, label = 'Lịch sử', variant = 'dot', empty, className }: {
  items: TimelineItem[];
  /** Names the list for screen readers (defaults to "Lịch sử"). */
  label?: string;
  variant?: 'dot' | 'icon';
  /** Shown instead of the list when there are no items. */
  empty?: ReactNode;
  className?: string;
}) {
  if (items.length === 0 && empty !== undefined) return <EmptyState size="sm">{empty}</EmptyState>;
  const icon = variant === 'icon';
  return (
    <ol aria-label={label} className={cx('flex flex-col', icon ? 'gap-4' : 'gap-3', className)}>
      {items.map((it, i) => {
        const tone = it.tone ?? (icon ? 'neutral' : 'primary');
        return (
          <li key={it.key} className="relative flex min-w-0 gap-3" data-tone={tone}>
            {i < items.length - 1 && (
              <span aria-hidden data-connector
                className={cx('absolute w-px bg-line', icon ? 'left-[0.9375rem] top-8 -bottom-4' : 'left-[0.28125rem] top-4 -bottom-3')} />
            )}
            {icon ? (
              <span aria-hidden className={cx('relative z-[1] inline-flex h-8 w-8 shrink-0 items-center justify-center rounded-full border [&>svg]:h-4 [&>svg]:w-4',
                iconTone[tone])}>{it.icon}</span>
            ) : (
              <span aria-hidden className={cx('relative z-[1] mt-1.5 h-2.5 w-2.5 shrink-0 rounded-full ring-4 ring-surface', dotTone[tone])} />
            )}
            <div className={cx('min-w-0 flex-1', icon && 'pt-1')}>
              <div className="flex flex-wrap items-center justify-between gap-2">
                <div className="flex min-w-0 flex-wrap items-center gap-1.5 text-sm font-medium text-ink">{it.title}</div>
                {it.aside && <div className="shrink-0">{it.aside}</div>}
              </div>
              {it.meta && <div className="mt-0.5 flex flex-wrap gap-x-2 text-caption text-ink-muted">{it.meta}</div>}
              {it.body && <div className="mt-0.5 text-sm text-ink">{it.body}</div>}
              {it.note && <div className="mt-1.5 rounded-lg bg-surface-2 px-3 py-2 text-xs leading-relaxed text-ink-muted">{it.note}</div>}
            </div>
          </li>
        );
      })}
    </ol>
  );
}
