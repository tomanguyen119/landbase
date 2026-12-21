import { AlertTriangle, Inbox, type LucideIcon } from 'lucide-react';
import { createElement, isValidElement, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../platform/http/errorMessage';
import { isHttpError } from '../platform/http/errors';
import { Button } from './Button';
import { cx } from './utils';

/** Page / section loading: a skeleton of a list (the shape of what is coming) instead of a bare spinner; the label stays for screen readers. */
export function Loading({ label }: { label?: string }) {
  const { t } = useTranslation();
  return (
    <div role="status" className="flex flex-col gap-3 p-1 py-4" aria-live="polite">
      <span className="sr-only">{label ?? t('app.loading')}</span>
      {[100, 92, 96, 84].map((w, i) => (
        <div key={i} aria-hidden className="flex items-center gap-3">
          <div className="lb-skeleton h-8 w-8 shrink-0 rounded-full" />
          <div className="flex flex-1 flex-col gap-1.5">
            <div className="lb-skeleton h-3 rounded" style={{ width: `${w * 0.45}%` }} />
            <div className="lb-skeleton h-2.5 rounded" style={{ width: `${w * 0.3}%` }} />
          </div>
        </div>
      ))}
    </div>
  );
}

export type EmptyStateProps = {
  /** Free content (the original API): rendered as the description. */
  children?: ReactNode;
  /** An element (<Users />) or a lucide icon component (icon={Users}). */
  icon?: ReactNode | LucideIcon;
  title?: ReactNode;
  description?: ReactNode;
  action?: ReactNode;
  /** compact for cards and table bodies. */
  size?: 'md' | 'sm';
  /** Alias of size="sm" (ui-polish API). */
  compact?: boolean;
  className?: string;
};

const isComponent = (x: unknown): x is LucideIcon =>
  typeof x === 'function' || (typeof x === 'object' && x !== null && !isValidElement(x) && '$$typeof' in x && 'render' in x);

/**
 * Empty state: an icon, an optional title, what is (not) there and the next step. Honest wording – "chưa có dữ liệu …", never invented numbers
 * (UI_BRIEF): when the server cannot provide the data yet, say so.
 */
export function EmptyState({ children, icon, title, description, action, size = 'md', compact, className }: EmptyStateProps) {
  const sm = compact || size === 'sm';
  const glyph = isComponent(icon) ? createElement(icon) : (icon as ReactNode) ?? <Inbox />;
  return (
    <div className={cx('flex flex-col items-center text-center text-sm text-ink-muted', sm ? 'gap-1.5 px-4 py-6' : 'gap-2 px-6 py-12', className)}>
      <span aria-hidden className={cx('mb-1 flex items-center justify-center rounded-full bg-surface-2 text-ink-subtle ring-1 ring-inset ring-line',
        sm ? 'h-9 w-9 [&>svg]:h-4 [&>svg]:w-4' : 'h-12 w-12 [&>svg]:h-5 [&>svg]:w-5')}>
        {glyph}
      </span>
      {title && <p className="font-medium text-ink">{title}</p>}
      {(description || children) && <div className="max-w-sm">{description}{children}</div>}
      {action && <div className="mt-2 flex flex-wrap items-center justify-center gap-2">{action}</div>}
    </div>
  );
}

export function ErrorState({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const { t } = useTranslation();
  return (
    <div role="alert" className="flex flex-col items-start gap-2 rounded-lg border border-danger/30 bg-danger-soft p-4 text-sm text-danger-fg">
      <div className="flex items-center gap-2 font-medium">
        <AlertTriangle className="h-4 w-4 shrink-0" aria-hidden />
        {errorMessage(error)}
      </div>
      {isHttpError(error) && error.details && Object.keys(error.details).length > 0 && (
        <ul className="list-inside list-disc text-xs">
          {Object.entries(error.details)
            .slice(0, 20)
            .map(([field, messages]) => (
              <li key={field}>
                <span className="font-mono">{field}</span>: {messages.join('; ')}
              </li>
            ))}
        </ul>
      )}
      {isHttpError(error) && (
        <div className="num text-xs opacity-80">
          {error.code}
          {error.traceId ? ` · trace ${error.traceId}` : ''}
        </div>
      )}
      {onRetry && (
        <Button variant="secondary" size="sm" onClick={onRetry}>
          {t('app.retry')}
        </Button>
      )}
    </div>
  );
}

/** Placeholder block while content loads (shimmer off under reduced motion). */
export function Skeleton({ className, lines }: { className?: string; lines?: number }) {
  if (lines && lines > 1)
    return (
      <div className={cx('flex flex-col gap-2', className)} aria-hidden>
        {Array.from({ length: lines }, (_, i) => (
          <div key={i} className={cx('lb-skeleton h-3 rounded-sm', i === lines - 1 ? 'w-2/3' : 'w-full')} />
        ))}
      </div>
    );
  return <div aria-hidden className={cx('lb-skeleton rounded-sm', className ?? 'h-4 w-full')} />;
}
