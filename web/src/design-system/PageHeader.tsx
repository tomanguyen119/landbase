import { ArrowLeft } from 'lucide-react';
import type { ReactNode } from 'react';
import { Link } from 'react-router';
import { cx } from './utils';

export type PageHeaderProps = {
  title: ReactNode;
  /** Primary actions, right-aligned (one primary button at most). */
  actions?: ReactNode;
  /** Original free slot under the title (kept): subtitle / meta line. */
  children?: ReactNode;
  /** One sentence: what this page is for. */
  description?: ReactNode;
  /** Breadcrumb node (the shell provides one; pages may pass their own). */
  breadcrumb?: ReactNode;
  /** Small label above the title (module name). */
  eyebrow?: ReactNode;
  /** Contextual toolbar under the title row: filters, view switches, bulk actions. */
  toolbar?: ReactNode;
  /** Back link above the title (detail pages – ui-polish 2026-12). Needs a Router. */
  back?: { to: string; label: string };
  /** Leading visual beside the title (avatar / icon). */
  leading?: ReactNode;
  className?: string;
};

/**
 * Page header (ADR-108 + ui-polish 2026-12): breadcrumb / back link → optional leading visual + title + description → actions (aligned to the title on
 * wide screens, wrapping under it on phones) → contextual toolbar. Backward compatible with { title, actions, children }.
 * The record's AI actions (domain-ui AiContextActions) are portalled into the [data-lb-ai-slot] before the page's own actions.
 */
export function PageHeader({ title, actions, children, description, breadcrumb, eyebrow, toolbar, back, leading, className }: PageHeaderProps) {
  return (
    <div className={cx('mb-6 flex flex-col gap-3', className)}>
      {breadcrumb && <div className="text-caption text-ink-muted">{breadcrumb}</div>}
      {back && (
        <Link to={back.to} className="-mb-1 inline-flex w-fit items-center gap-1 rounded-md text-sm text-ink-muted transition-colors duration-fast hover:text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus">
          <ArrowLeft className="h-4 w-4" aria-hidden />{back.label}
        </Link>
      )}
      <div className="flex flex-wrap items-start justify-between gap-x-4 gap-y-3">
        <div className="flex min-w-0 items-center gap-3">
          {leading}
          <div className="min-w-0">
            {eyebrow && <div className="mb-0.5 text-caption font-medium text-ink-muted">{eyebrow}</div>}
            <h1 className="font-display text-title-sm font-semibold tracking-tight text-ink sm:text-title">{title}</h1>
            {description && <p className="mt-1 max-w-3xl text-sm leading-relaxed text-ink-muted">{description}</p>}
            {children && <div className="mt-1.5 text-sm leading-relaxed text-ink-muted">{children}</div>}
          </div>
        </div>
        <div className="flex flex-wrap items-center gap-2 empty:hidden">
          <span data-lb-ai-slot className="contents" />
          {actions}
        </div>
      </div>
      {toolbar && <div className="flex flex-wrap items-center gap-2">{toolbar}</div>}
    </div>
  );
}
