import { AlertTriangle, Inbox, Loader2 } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../platform/http/errorMessage';
import { isHttpError } from '../platform/http/errors';
import { Button } from './Button';
import { cx } from './utils';

export function Loading({ label }: { label?: string }) {
  const { t } = useTranslation();
  return (
    <div role="status" className="flex items-center gap-2 p-6 text-sm text-ink-muted">
      <Loader2 className="h-4 w-4 animate-spin" aria-hidden />
      {label ?? t('app.loading')}
    </div>
  );
}

export type EmptyStateProps = {
  /** Free content (the original API): rendered as the description. */
  children?: ReactNode;
  icon?: ReactNode;
  title?: ReactNode;
  description?: ReactNode;
  action?: ReactNode;
  /** compact for cards and table bodies. */
  size?: 'md' | 'sm';
  className?: string;
};

/**
 * Empty state: an icon, an optional title, what is (not) there and the next step. Honest wording – "chưa có dữ liệu …", never invented numbers
 * (UI_BRIEF): when the server cannot provide the data yet, say so.
 */
export function EmptyState({ children, icon, title, description, action, size = 'md', className }: EmptyStateProps) {
  return (
    <div className={cx('flex flex-col items-center text-center text-sm text-ink-muted', size === 'sm' ? 'gap-1.5 p-4' : 'gap-2 p-8', className)}>
      <span aria-hidden className={cx('flex items-center justify-center rounded-full bg-surface-2 text-ink-subtle', size === 'sm' ? 'h-8 w-8' : 'h-11 w-11',
        '[&>svg]:h-5 [&>svg]:w-5')}>
        {icon ?? <Inbox />}
      </span>
      {title && <p className="text-headline text-ink">{title}</p>}
      {(description || children) && <div className="max-w-prose">{description}{children}</div>}
      {action && <div className="mt-2 flex flex-wrap items-center justify-center gap-2">{action}</div>}
    </div>
  );
}

export function ErrorState({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const { t } = useTranslation();
  return (
    <div role="alert" className="flex flex-col items-start gap-2 rounded-md border border-danger/30 bg-danger-soft p-4 text-sm text-danger-fg">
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
          <div key={i} className={cx('h-3 rounded-sm bg-surface-2 motion-safe:animate-pulse', i === lines - 1 ? 'w-2/3' : 'w-full')} />
        ))}
      </div>
    );
  return <div aria-hidden className={cx('rounded-sm bg-surface-2 motion-safe:animate-pulse', className ?? 'h-4 w-full')} />;
}
