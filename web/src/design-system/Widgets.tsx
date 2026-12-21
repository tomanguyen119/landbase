import { ArrowDownRight, ArrowUpRight, Minus } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { KpiCard } from './charts/KpiCard';
import type { Unit } from './charts/format';
import { deltaPct, formatPct } from './charts/format';
import { ChartFrame, type ChartState } from './charts/common';
import { Avatar, type Tone } from './Badge';
import { cx, focusRing } from './utils';
import { formatDateTime } from '../platform/format';

/**
 * Dashboard widget: title (+ optional source / period line), a headline value, signed delta with arrow + text (never colour alone),
 * a sparkline / chart slot and actions. Loading / error / empty go through the chart frame, so widgets and charts behave alike.
 */
export function DashboardWidget({ title, subtitle, value, delta, sparkline, actions, children, footer, className, ...state }: ChartState & {
  title: ReactNode;
  /** Period, unit or data source ("Nguồn: sổ cái, 30/11/2026"). */
  subtitle?: ReactNode;
  value?: ReactNode;
  /** Change vs the previous period: current / previous values or a ready percentage. */
  delta?: { current: number | null; previous: number | null; goodWhen?: 'UP' | 'DOWN'; label?: string } | { pct: number | null; goodWhen?: 'UP' | 'DOWN'; label?: string };
  sparkline?: ReactNode;
  actions?: ReactNode;
  children?: ReactNode;
  footer?: ReactNode;
  className?: string;
}) {
  return (
    <section className={cx('flex min-w-0 flex-col gap-3 rounded-lg border border-line bg-surface p-4 shadow-card', className)}>
      <header className="flex items-start justify-between gap-2">
        <div className="min-w-0">
          {/* two lines before clipping: on a phone two tiles share a row, and a cut-off name ("Doanh số ký (trướ…") hides the meaning */}
          <h3 className="line-clamp-2 break-words text-sm font-medium text-ink-muted">{title}</h3>
          {subtitle && <p className="line-clamp-2 break-words text-caption text-ink-subtle">{subtitle}</p>}
        </div>
        {actions && <div className="flex shrink-0 items-center gap-1">{actions}</div>}
      </header>
      <ChartFrame {...state}>
        <div className="flex h-full flex-col gap-2">
          {(value !== undefined || sparkline) && (
            <div className="flex items-end justify-between gap-3">
              <div className="min-w-0">
                {value !== undefined && <div className="num truncate text-title text-ink">{value}</div>}
                {delta && <Delta {...delta} />}
              </div>
              {sparkline && <div className="shrink-0">{sparkline}</div>}
            </div>
          )}
          {children}
        </div>
      </ChartFrame>
      {footer && <footer className="border-t border-line pt-2 text-caption text-ink-muted">{footer}</footer>}
    </section>
  );
}

/** Signed change with arrow and text; colour = direction × whether up is good. */
export function Delta(d: { current?: number | null; previous?: number | null; pct?: number | null; goodWhen?: 'UP' | 'DOWN'; label?: string }) {
  const pct = 'pct' in d && d.pct !== undefined ? d.pct : deltaPct(d.current ?? null, d.previous ?? null);
  const good = pct === null || pct === 0 ? null : (pct > 0) === ((d.goodWhen ?? 'UP') === 'UP');
  const Icon = pct === null || pct === 0 ? Minus : pct > 0 ? ArrowUpRight : ArrowDownRight;
  return (
    <div className={cx('flex items-center gap-1 text-caption', good === null ? 'text-ink-muted' : good ? 'text-success-fg' : 'text-danger-fg')} data-testid="ds-delta">
      <Icon className="h-3.5 w-3.5 shrink-0" aria-hidden />
      <span className="num font-medium">{pct === null ? '—' : formatPct(pct)}</span>
      {d.label && <span className="truncate text-ink-muted">{d.label}</span>}
    </div>
  );
}

/** KPI stat: a labelled card around the chart library's KpiCard (compact value, delta vs the named period, sparkline). */
export function Stat({ label, value, unit, previous, goodWhen, trend, periodLabel, previousLabel, className, ...state }: ChartState & {
  label: ReactNode; value: number | null; unit: Unit; previous?: number | null; goodWhen?: 'UP' | 'DOWN'; trend?: (number | null)[];
  periodLabel?: string; previousLabel?: string; className?: string;
}) {
  return (
    <section className={cx('flex min-h-[8.5rem] min-w-0 flex-col gap-2 rounded-lg border border-line bg-surface p-4 shadow-card', className)}>
      <h3 className="truncate text-sm font-medium text-ink-muted">{label}</h3>
      <ChartFrame {...state} className="flex-1">
        <KpiCard value={value} unit={unit} previous={previous} goodWhen={goodWhen} trend={trend} periodLabel={periodLabel} previousLabel={previousLabel} />
      </ChartFrame>
    </section>
  );
}

const dotTone: Record<Tone, string> = {
  neutral: 'bg-ink-subtle', primary: 'bg-primary', success: 'bg-success', warning: 'bg-warning', danger: 'bg-danger', info: 'bg-info', ai: 'bg-ai', map: 'bg-map-accent', signed: 'bg-signed',
};

/** One notification row (notification centre, inbox): icon or actor avatar, title, body, time (UTC instant → Vietnam time), unread marker. */
export function NotificationItem({ title, body, at, unread, tone = 'primary', icon, actor, onClick, actions, className }: {
  title: ReactNode; body?: ReactNode; at?: string | null; unread?: boolean; tone?: Tone; icon?: ReactNode; actor?: string;
  onClick?: () => void; actions?: ReactNode; className?: string;
}) {
  const { t } = useTranslation();
  const content = (
    <>
      <span className="relative mt-0.5 shrink-0">
        {actor ? <Avatar name={actor} size="sm" /> : (
          <span aria-hidden className="flex h-7 w-7 items-center justify-center rounded-full bg-surface-2 text-ink-muted [&>svg]:h-4 [&>svg]:w-4">{icon}</span>
        )}
      </span>
      <span className="min-w-0 flex-1 text-left">
        <span className={cx('block text-sm', unread ? 'font-semibold text-ink' : 'text-ink')}>{title}</span>
        {body && <span className="mt-0.5 line-clamp-2 block text-caption text-ink-muted">{body}</span>}
        {at && <span className="num mt-0.5 block text-footnote text-ink-subtle">{formatDateTime(at)}</span>}
      </span>
      {unread && <span className={cx('mt-1.5 h-2 w-2 shrink-0 rounded-full', dotTone[tone])} role="img" aria-label={t('ds.notification.unread')} />}
    </>
  );
  return (
    <div className={cx('group flex items-start gap-2 rounded-md', unread && 'bg-primary-soft/40', className)}>
      {onClick ? (
        <button type="button" onClick={onClick} className={cx('flex min-w-0 flex-1 items-start gap-3 rounded-md p-2.5 hover:bg-surface-2', focusRing)}>{content}</button>
      ) : <div className="flex min-w-0 flex-1 items-start gap-3 p-2.5">{content}</div>}
      {actions && <div className="flex shrink-0 items-center gap-1 p-2">{actions}</div>}
    </div>
  );
}
