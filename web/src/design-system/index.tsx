import { AlertTriangle, Inbox, Loader2, X } from 'lucide-react';
import { useEffect, useId, useRef, type ButtonHTMLAttributes, type InputHTMLAttributes, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../platform/http/errorMessage';
import { isHttpError } from '../platform/http/errors';

const cx = (...c: Array<string | false | null | undefined>) => c.filter(Boolean).join(' ');

type ButtonProps = ButtonHTMLAttributes<HTMLButtonElement> & { variant?: 'primary' | 'secondary' | 'ghost' | 'danger'; loading?: boolean };
export function Button({ variant = 'secondary', loading, className, children, disabled, ...rest }: ButtonProps) {
  const styles = {
    primary: 'bg-primary text-white dark:text-navy hover:bg-primary-dark',
    secondary: 'bg-surface text-ink border border-line-strong hover:bg-surface-2',
    ghost: 'text-ink-muted hover:bg-surface-2',
    danger: 'bg-danger text-white hover:opacity-90',
  }[variant];
  return (
    <button
      {...rest}
      disabled={disabled || loading}
      aria-busy={loading || undefined}
      className={cx(
        'inline-flex items-center justify-center gap-2 rounded-md px-3 py-1.5 text-sm font-medium focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary disabled:cursor-not-allowed disabled:opacity-60',
        styles,
        className,
      )}
    >
      {loading && <Loader2 className="h-4 w-4 animate-spin" aria-hidden />}
      {children}
    </button>
  );
}

export function Card({ title, actions, children, className }: { title?: ReactNode; actions?: ReactNode; children: ReactNode; className?: string }) {
  return (
    <section className={cx('min-w-0 rounded-lg border border-line bg-surface', className)}>
      {(title || actions) && (
        <header className="flex items-center justify-between gap-2 border-b border-line px-4 py-2.5">
          <h2 className="text-sm font-semibold">{title}</h2>
          <div className="flex items-center gap-2">{actions}</div>
        </header>
      )}
      <div className="p-4">{children}</div>
    </section>
  );
}

export function Loading({ label }: { label?: string }) {
  const { t } = useTranslation();
  return (
    <div role="status" className="flex items-center gap-2 p-6 text-sm text-ink-muted">
      <Loader2 className="h-4 w-4 animate-spin" aria-hidden />
      {label ?? t('app.loading')}
    </div>
  );
}

export function EmptyState({ children }: { children: ReactNode }) {
  return (
    <div className="flex flex-col items-center gap-2 p-8 text-center text-sm text-ink-muted">
      <Inbox className="h-6 w-6" aria-hidden />
      {children}
    </div>
  );
}

export function ErrorState({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const { t } = useTranslation();
  return (
    <div role="alert" className="flex flex-col items-start gap-2 rounded-md border border-danger/40 bg-danger-soft p-4 text-sm text-danger-fg">
      <div className="flex items-center gap-2 font-medium">
        <AlertTriangle className="h-4 w-4" aria-hidden />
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
        <div className="text-xs opacity-80">
          {error.code}
          {error.traceId ? ` · trace ${error.traceId}` : ''}
        </div>
      )}
      {onRetry && (
        <Button variant="secondary" onClick={onRetry}>
          {t('app.retry')}
        </Button>
      )}
    </div>
  );
}

export function Field({ label, error, ...rest }: InputHTMLAttributes<HTMLInputElement> & { label: string; error?: string }) {
  const id = useId();
  return (
    <div className="flex flex-col gap-1">
      <label htmlFor={id} className="text-sm font-medium">
        {label}
      </label>
      <input
        id={id}
        aria-invalid={error ? true : undefined}
        aria-describedby={error ? `${id}-err` : undefined}
        className="rounded-md border border-line-strong bg-surface px-3 py-1.5 text-sm text-ink focus:outline focus:outline-2 focus:outline-primary"
        {...rest}
      />
      {error && (
        <span id={`${id}-err`} className="text-xs text-danger-fg">
          {error}
        </span>
      )}
    </div>
  );
}

/** The one modal backdrop of the app: clearly dimmed in light and dark themes, scrolls when the dialog is taller than the screen. */
export const dialogOverlayCls = 'fixed inset-0 z-50 flex justify-center overflow-y-auto bg-black/50 p-4 backdrop-blur-[1px] dark:bg-black/70';

/** Modal dialog: focus moves inside on open, Esc closes, focus returns to the opener. */
/** size "wide" for dialogs that hold a table (statement detail); the default suits forms. */
export function Dialog({ open, title, onClose, children, size = 'md' }: { open: boolean; title: string; onClose: () => void; children: ReactNode;
  size?: 'md' | 'wide' }) {
  const ref = useRef<HTMLDivElement>(null);
  const { t } = useTranslation();
  useEffect(() => {
    if (!open) return;
    const opener = document.activeElement as HTMLElement | null;
    ref.current?.querySelector<HTMLElement>('input, button, select, textarea')?.focus();
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose();
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
      opener?.focus?.();
    };
  }, [open, onClose]);
  if (!open) return null;
  return (
    <div className={cx(dialogOverlayCls, 'items-start')}>
      <div ref={ref} role="dialog" aria-modal="true" aria-label={title} className={cx('my-auto w-full rounded-lg border border-line bg-surface shadow-xl', size === 'wide' ? 'max-w-4xl' : 'max-w-md')}>
        <header className="flex items-center justify-between border-b border-line px-4 py-2.5">
          <h2 className="text-sm font-semibold">{title}</h2>
          <button aria-label={t('app.close')} onClick={onClose} className="rounded p-1 text-ink-muted hover:bg-surface-2">
            <X className="h-4 w-4" aria-hidden />
          </button>
        </header>
        <div className="p-4">{children}</div>
      </div>
    </div>
  );
}

export function PageHeader({ title, actions, children }: { title: ReactNode; actions?: ReactNode; children?: ReactNode }) {
  return (
    <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
      <div>
        <h1 className="text-xl font-semibold">{title}</h1>
        {children && <div className="mt-1 text-sm text-ink-muted">{children}</div>}
      </div>
      {actions && <div className="flex items-center gap-2">{actions}</div>}
    </div>
  );
}

export { cx };
