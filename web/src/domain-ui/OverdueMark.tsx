import { cx } from '../design-system';
import { elapsedSince } from '../platform/format';

/**
 * A missed deadline, calm like the leads list: a small dot and the label, plus how long ago when the deadline is given ("Quá hạn · 3 giờ") –
 * amber in the first day, red after – so a queue of late items does not read as a wall of red badges.
 */
export function OverdueMark({ show, label, since, days }: { show: boolean; label: string; since?: string | null; days?: number }) {
  if (!show) return null;
  // whole days already counted by the server (e.g. days past due after grace) win over a live count from the deadline
  const late = days !== undefined && days > 0 ? { text: `${days} ngày`, hours: days * 24 } : elapsedSince(since);
  const red = !late || late.hours >= 24;
  return (
    <span className={cx('inline-flex items-center gap-1.5 whitespace-nowrap text-xs font-medium', red ? 'text-danger-fg' : 'text-warning-fg')}>
      <span aria-hidden className={cx('h-1.5 w-1.5 shrink-0 rounded-full', red ? 'bg-danger' : 'bg-warning')} />
      {late ? `${label} · ${late.text}` : label}
    </span>
  );
}
