import type { ReactNode } from 'react';
import { cx } from './utils';

export type PageHeaderProps = {
  title: ReactNode;
  /** Primary actions, right-aligned (one primary button at most). */
  actions?: ReactNode;
  /** Original free slot under the title (kept). */
  children?: ReactNode;
  /** One sentence: what this page is for. */
  description?: ReactNode;
  /** Breadcrumb node (the shell provides one; pages may pass their own). */
  breadcrumb?: ReactNode;
  /** Small label above the title (module name). */
  eyebrow?: ReactNode;
  /** Contextual toolbar under the title row: filters, view switches, bulk actions. */
  toolbar?: ReactNode;
  className?: string;
};

/** Page header (ADR-108): breadcrumb → title + description → primary actions → contextual toolbar. Backward compatible with { title, actions, children }. */
export function PageHeader({ title, actions, children, description, breadcrumb, eyebrow, toolbar, className }: PageHeaderProps) {
  return (
    <div className={cx('mb-4 flex flex-col gap-3', className)}>
      {breadcrumb && <div className="text-caption text-ink-muted">{breadcrumb}</div>}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="min-w-0">
          {eyebrow && <div className="mb-0.5 text-caption font-medium text-ink-muted">{eyebrow}</div>}
          <h1 className="text-xl font-semibold tracking-tight text-ink">{title}</h1>
          {description && <p className="mt-0.5 max-w-3xl text-sm text-ink-muted">{description}</p>}
          {children && <div className="mt-1 text-sm text-ink-muted">{children}</div>}
        </div>
        {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
      </div>
      {toolbar && <div className="flex flex-wrap items-center gap-2">{toolbar}</div>}
    </div>
  );
}
