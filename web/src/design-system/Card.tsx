import type { ReactNode } from 'react';
import { cx } from './utils';

export type CardProps = {
  title?: ReactNode;
  actions?: ReactNode;
  children: ReactNode;
  className?: string;
  /** One line under the title. */
  description?: ReactNode;
  footer?: ReactNode;
  /** Body padding: md (default, as before), sm for dense widgets, none for edge-to-edge tables and maps. */
  padding?: 'none' | 'sm' | 'md';
  /** "flat" drops the shadow (cards nested in cards). */
  tone?: 'raised' | 'flat';
};

/** Card (ADR-108): surface, hairline border, soft shadow, radius lg. The header keeps an h2 as before. */
export function Card({ title, actions, children, className, description, footer, padding = 'md', tone = 'raised' }: CardProps) {
  return (
    <section className={cx('min-w-0 rounded-lg border border-line bg-surface', tone === 'raised' && 'shadow-card', className)}>
      {(title || actions) && (
        // actions drop under the title when there is no room beside it (no three-line title next to a button – ui-polish round 7)
        <header className="flex min-h-12 flex-wrap items-center justify-between gap-x-2 gap-y-2 border-b border-line px-5 py-3">
          <div className="min-w-0">
            <h2 className="text-sm font-semibold tracking-tight text-ink">{title}</h2>
            {description && <p className="text-caption text-ink-muted">{description}</p>}
          </div>
          {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
        </header>
      )}
      <div className={padding === 'none' ? '' : padding === 'sm' ? 'p-3' : 'p-5'}>{children}</div>
      {footer && <footer className="flex items-center justify-end gap-2 border-t border-line px-5 py-3">{footer}</footer>}
    </section>
  );
}
