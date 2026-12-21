import type { IconComponent } from '../icons/createLcIcon';
import type { ReactNode } from 'react';
import { NavLink } from 'react-router';
import { cx } from '../index';

/**
 * A tab of the phone tab bar: a destination (to), a button (onClick, e.g. "Menu"), or a custom control (slot, e.g. the notification bell,
 * rendered as is with the label under it).
 */
/** `short`: the tab caption when the full label does not fit a fifth of a phone (the full label stays the accessible name). */
export type MobileTab = { key: string; label: string; short?: string; icon: IconComponent; to?: string; end?: boolean; onClick?: () => void; expanded?: boolean; slot?: ReactNode };

const cell = 'flex min-w-0 flex-1 flex-col items-center justify-center gap-0.5 px-1 pt-1.5 pb-1 text-[11px] font-medium outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary/60';

/** Bottom tab bar for phones (< 640 px, ADR-109): glass surface, safe-area padding, 4–5 tabs. */
export function MobileTabBar({ tabs, label }: { tabs: MobileTab[]; label: string }) {
  return (
    <nav aria-label={label}
      className="fixed inset-x-0 bottom-0 z-30 border-t border-line bg-surface/85 pb-[env(safe-area-inset-bottom)] backdrop-blur-xl supports-[backdrop-filter]:bg-surface/75">
      <ul className="mx-auto flex max-w-lg">
        {tabs.map((tab) => (
          <li key={tab.key} className="flex min-w-0 flex-1">
            {tab.slot ? (
              <div className={cx(cell, 'text-ink-muted')} data-tab={tab.key}>
                {tab.slot}
                <span aria-hidden className="truncate">{tab.label}</span>
              </div>
            ) : tab.to ? (
              <NavLink to={tab.to} end={tab.end} aria-label={tab.short ? tab.label : undefined}
                className={({ isActive }) => cx(cell, isActive ? 'text-primary' : 'text-ink-muted')}>
                <tab.icon className="h-5 w-5" aria-hidden />
                <span className="truncate">{tab.short ?? tab.label}</span>
              </NavLink>
            ) : (
              <button type="button" onClick={tab.onClick} aria-expanded={tab.expanded} className={cx(cell, tab.expanded ? 'text-primary' : 'text-ink-muted')}>
                <tab.icon className="h-5 w-5" aria-hidden />
                <span className="truncate">{tab.label}</span>
              </button>
            )}
          </li>
        ))}
      </ul>
    </nav>
  );
}
