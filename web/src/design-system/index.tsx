import { AlertTriangle, ArrowLeft, Inbox, Loader2, X, type LucideIcon } from 'lucide-react';
import { Link } from 'react-router';
import { useEffect, useId, useRef, type ButtonHTMLAttributes, type CSSProperties, type InputHTMLAttributes, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../platform/http/errorMessage';
import { isHttpError } from '../platform/http/errors';
import { MonthInput } from './DateInput';

const cx = (...c: Array<string | false | null | undefined>) => c.filter(Boolean).join(' ');

type ButtonProps = ButtonHTMLAttributes<HTMLButtonElement> & { variant?: 'primary' | 'secondary' | 'ghost' | 'danger'; loading?: boolean };
export function Button({ variant = 'secondary', loading, className, children, disabled, ...rest }: ButtonProps) {
  const styles = {
    primary: 'bg-primary text-white shadow-sm shadow-navy/20 hover:bg-primary/90 active:bg-primary-dark dark:text-navy dark:shadow-none',
    secondary: 'bg-surface text-ink border border-line-strong shadow-[0_1px_1px_0_rgb(11_31_59/0.04)] hover:border-ink-subtle/50 hover:bg-surface-2 active:bg-line dark:shadow-none',
    ghost: 'text-ink-muted hover:bg-surface-2 hover:text-ink active:bg-line',
    danger: 'bg-danger text-white shadow-sm hover:bg-danger/90 active:opacity-80',
  }[variant];
  return (
    <button
      {...rest}
      disabled={disabled || loading}
      aria-busy={loading || undefined}
      className={cx(
        'inline-flex min-h-9 [@media(pointer:coarse)]:min-h-11 items-center justify-center gap-2 whitespace-nowrap rounded-lg px-3.5 py-1.5 text-sm font-medium transition-[background-color,border-color,color,box-shadow,opacity] duration-150 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-teal disabled:cursor-not-allowed disabled:opacity-50',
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
    <section className={cx('lb-card min-w-0 rounded-xl border border-line bg-surface', className)}>
      {(title || actions) && (
        <header className="flex min-h-12 flex-wrap items-center justify-between gap-x-2 gap-y-2 border-b border-line px-5 py-3">
          <h2 className="text-sm font-semibold tracking-tight text-ink">{title}</h2>
          <div className="flex items-center gap-2">{actions}</div>
        </header>
      )}
      <div className="p-5">{children}</div>
    </section>
  );
}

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

/**
 * Empty state: an icon chip, an optional title, the helpful text (children) and an optional primary action – never a bare "no data".
 * `compact` for empty sections inside a card.
 */
export function EmptyState({ children, title, icon: Icon = Inbox, action, compact }: { children?: ReactNode; title?: ReactNode; icon?: LucideIcon;
  action?: ReactNode; compact?: boolean }) {
  return (
    <div className={cx('flex flex-col items-center text-center text-sm text-ink-muted', compact ? 'gap-1.5 px-4 py-6' : 'gap-2 px-6 py-12')}>
      <span className={cx('mb-1 flex items-center justify-center rounded-full bg-surface-2 text-ink-subtle ring-1 ring-inset ring-line', compact ? 'h-9 w-9' : 'h-12 w-12')}>
        <Icon className={compact ? 'h-4 w-4' : 'h-5 w-5'} aria-hidden />
      </span>
      {title && <p className="font-medium text-ink">{title}</p>}
      {children && <div className="max-w-sm">{children}</div>}
      {action && <div className="mt-2">{action}</div>}
    </div>
  );
}

export function ErrorState({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const { t } = useTranslation();
  return (
    <div role="alert" className="flex flex-col items-start gap-2 rounded-xl border border-danger/30 bg-danger-soft p-4 text-sm text-danger-fg">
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
      <label htmlFor={id} className="text-sm font-medium text-ink">
        {label}
      </label>
      {rest.type === 'month' ? (
        // a month reads "Tháng 4/2026" in every browser language, never "April 2026"
        <MonthInput id={id} aria-describedby={error ? `${id}-err` : undefined}
          className="h-9 w-full rounded-lg border border-line-strong bg-surface" {...rest} value={rest.value === undefined ? undefined : String(rest.value)} />
      ) : (
        <input
          id={id}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? `${id}-err` : undefined}
          className="h-9 rounded-lg border border-line-strong bg-surface px-3 text-sm text-ink placeholder:text-ink-subtle"
          {...rest}
        />
      )}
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
      <div ref={ref} role="dialog" aria-modal="true" aria-label={title} className={cx('my-auto w-full rounded-xl border border-line bg-surface shadow-2xl shadow-navy/20', size === 'wide' ? 'max-w-4xl' : 'max-w-md')}>
        <header className="flex items-center justify-between border-b border-line px-5 py-3">
          <h2 className="text-base font-semibold tracking-tight">{title}</h2>
          <button aria-label={t('app.close')} onClick={onClose} className="rounded-md p-1.5 text-ink-muted transition-colors hover:bg-surface-2 hover:text-ink">
            <X className="h-4 w-4" aria-hidden />
          </button>
        </header>
        <div className="p-5">{children}</div>
      </div>
    </div>
  );
}

/**
 * Page header: an optional back link above, an optional leading visual (avatar / icon), H1 (display face), an optional subtitle / meta line,
 * actions aligned to the title on wide screens and wrapping under it on phones.
 */
export function PageHeader({ title, actions, children, back, leading }: { title: ReactNode; actions?: ReactNode; children?: ReactNode;
  back?: { to: string; label: string }; leading?: ReactNode }) {
  return (
    <div className="mb-6">
      {back && (
        <Link to={back.to} className="mb-2 inline-flex items-center gap-1 rounded-md text-sm text-ink-muted transition-colors hover:text-ink">
          <ArrowLeft className="h-4 w-4" aria-hidden />{back.label}
        </Link>
      )}
      <div className="flex flex-wrap items-start justify-between gap-x-4 gap-y-3">
        <div className="flex min-w-0 items-center gap-3">
          {leading}
          <div className="min-w-0">
            <h1 className="font-display text-[1.375rem] font-semibold leading-tight tracking-tight text-ink sm:text-2xl">{title}</h1>
            {children && <div className="mt-1.5 text-sm leading-relaxed text-ink-muted">{children}</div>}
          </div>
        </div>
        <div className="flex flex-wrap items-center gap-2 empty:hidden">
          {/* the record's AI actions (domain-ui AiContextActions) are portalled here, before the page's own actions */}
          <span data-lb-ai-slot className="contents" />
          {actions}
        </div>
      </div>
    </div>
  );
}

/** Initials of a person's name: first and last word – "Nguyễn Văn An" → "NA"; one word → its first two letters. */
export function initials(name: string | null | undefined): string {
  // letters only: a bracketed suffix ("(mẫu)") and punctuation never become an initial
  const w = (name ?? '').replace(/\([^)]*\)?/g, ' ').split(/\s+/).map((x) => x.replace(/[^\p{L}\p{N}]/gu, '')).filter(Boolean);
  if (w.length === 0) return '?';
  if (w.length === 1) return w[0]!.slice(0, 2).toUpperCase();
  return (w[0]![0]! + w[w.length - 1]![0]!).toUpperCase();
}

/** Avatar: initials on the brand tint (no photo store yet); decorative next to the visible name. */
export function Avatar({ name, size = 'sm' }: { name: string | null | undefined; size?: 'sm' | 'md' | 'lg' }) {
  const dims = { sm: 'h-7 w-7 text-[11px]', md: 'h-9 w-9 text-xs', lg: 'h-12 w-12 text-base' }[size];
  return (
    <span aria-hidden className={cx('inline-flex shrink-0 select-none items-center justify-center rounded-full bg-primary-soft font-semibold tracking-wide text-primary-dark ring-1 ring-inset ring-line', dims)}>
      {initials(name)}
    </span>
  );
}

/**
 * Key figures under a detail header: 2–5 labelled values (amounts, dates, counts) in one hairline card, divided into equal cells; wraps to
 * two columns on phones. Values use tabular figures; `hint` is a short secondary line (e.g. "gồm VAT").
 */
export function KeyFigures({ items, className }: { items: { label: ReactNode; value: ReactNode; hint?: ReactNode; emphasis?: boolean }[]; className?: string }) {
  return (
    <dl className={cx('lb-card mb-4 grid grid-cols-2 gap-px overflow-hidden rounded-xl border border-line bg-line sm:[grid-template-columns:repeat(var(--n),minmax(0,1fr))]', className)}
      style={{ '--n': items.length } as CSSProperties}>
      {items.map((it, i) => (
        <div key={i} className={cx('min-w-0 bg-surface px-4 py-3.5 sm:px-5', items.length % 2 === 1 && i === items.length - 1 && 'col-span-2 sm:col-span-1')}>
          <dt className="truncate text-xs font-medium !text-ink-subtle">{it.label}</dt>
          <dd className={cx('mt-1 break-words font-display font-semibold tabular-nums tracking-tight sm:truncate', it.emphasis ? 'text-base sm:text-xl' : 'text-base sm:text-lg')}>{it.value}</dd>
          {it.hint && <div className="mt-0.5 truncate text-xs text-ink-subtle">{it.hint}</div>}
        </div>
      ))}
    </dl>
  );
}

export type TimelineItem = { key: string; title: ReactNode; meta?: ReactNode; note?: ReactNode; tone?: 'default' | 'success' | 'warning' | 'danger' };
/** Vertical timeline (oldest first): a dot per event on a hairline rail, the event, who / when, and an optional quoted note. */
export function Timeline({ items }: { items: TimelineItem[] }) {
  const dot = { default: 'bg-primary/70 dark:bg-teal', success: 'bg-success', warning: 'bg-warning', danger: 'bg-danger' };
  return (
    <ol className="relative">
      {items.map((it, i) => (
        <li key={it.key} className="relative flex gap-3 pb-4 last:pb-0">
          {i < items.length - 1 && <span aria-hidden className="absolute bottom-0 left-[5px] top-4 w-px bg-line-strong" />}
          <span aria-hidden className={cx('mt-1.5 h-[11px] w-[11px] shrink-0 rounded-full ring-4 ring-surface', dot[it.tone ?? 'default'])} />
          <div className="min-w-0 text-sm">
            <div className="font-medium text-ink">{it.title}</div>
            {it.meta && <div className="mt-0.5 text-xs text-ink-muted tabular-nums">{it.meta}</div>}
            {it.note && <div className="mt-1.5 rounded-lg bg-surface-2 px-3 py-2 text-xs leading-relaxed text-ink-muted">{it.note}</div>}
          </div>
        </li>
      ))}
    </ol>
  );
}

export type MobileCard = { key: string | number; title: ReactNode; subtitle?: ReactNode; trailing?: ReactNode; leading?: ReactNode;
  detail?: ReactNode; to?: string; onClick?: () => void; selected?: boolean };
/**
 * Phone layout for a list table: below md the table is hidden (`hidden md:table`) and each row becomes a card —
 * title + one secondary line on the left, the status pill (or amount) on the right, an optional detail line below.
 */
export function MobileCardList({ items, className }: { items: MobileCard[]; className?: string }) {
  return (
    <ul className={cx('divide-y divide-line md:hidden', className)}>
      {items.map((it) => {
        const body = (
          <>
            {it.leading}
            <span className="min-w-0 flex-1">
              <span className="flex items-start justify-between gap-3">
                <span className="min-w-0">
                  <span className="block truncate font-medium text-ink">{it.title}</span>
                  {it.subtitle && <span className="mt-0.5 block truncate text-xs text-ink-muted tabular-nums">{it.subtitle}</span>}
                </span>
                {it.trailing && <span className="shrink-0 text-right">{it.trailing}</span>}
              </span>
              {it.detail && <span className="mt-1.5 block text-xs text-ink-muted tabular-nums">{it.detail}</span>}
            </span>
          </>
        );
        const cls = cx('flex w-full items-center gap-3 px-4 py-3 text-left text-sm transition-colors active:bg-surface-2',
          it.selected && 'bg-primary-soft');
        return (
          <li key={it.key}>
            {it.to ? <Link to={it.to} className={cls}>{body}</Link>
              : it.onClick ? <button type="button" onClick={it.onClick} aria-pressed={it.selected} className={cls}>{body}</button>
              : <div className={cls}>{body}</div>}
          </li>
        );
      })}
    </ul>
  );
}

export { cx };
export { MonthInput };
export { AddInDialog, OverflowMenu, type OverflowItem } from './actions';
export { EdgeScroll } from './EdgeScroll';
