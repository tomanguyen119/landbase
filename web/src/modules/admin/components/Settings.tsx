import { ChevronRight, type LucideIcon } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { cx, focusRing } from '../../../design-system';

/**
 * Settings-style grouped lists (wave 2, Agent 18 – proposed for promotion to the design system): a section title above a rounded group of
 * rows separated by hairlines, in the spirit of a system settings app. Rows are links (chevron) or show a value on the right.
 */
export type IconTone = 'primary' | 'map' | 'success' | 'warning' | 'danger' | 'ai' | 'info' | 'neutral';

const iconTones: Record<IconTone, string> = {
  primary: 'bg-primary-soft text-primary-dark',
  map: 'bg-map-accent-soft text-map-accent-fg',
  success: 'bg-success-soft text-success-fg',
  warning: 'bg-warning-soft text-warning-fg',
  danger: 'bg-danger-soft text-danger-fg',
  ai: 'bg-ai-soft text-ai',
  info: 'bg-info-soft text-info-fg',
  neutral: 'bg-surface-2 text-ink-muted',
};

export function SettingsIcon({ icon: Icon, tone = 'primary', size = 'md' }: { icon: LucideIcon; tone?: IconTone; size?: 'md' | 'lg' }) {
  return (
    <span aria-hidden className={cx('flex shrink-0 items-center justify-center rounded-md', size === 'lg' ? 'h-10 w-10' : 'h-8 w-8', iconTones[tone])}>
      <Icon className={size === 'lg' ? 'h-5 w-5' : 'h-4 w-4'} />
    </span>
  );
}

/** A titled group of rows. `footer` is a short explanation under the group. */
export function SettingsSection({ title, description, footer, children, className, id }: {
  title?: ReactNode; description?: ReactNode; footer?: ReactNode; children: ReactNode; className?: string; id?: string;
}) {
  return (
    <section aria-labelledby={title && id ? id : undefined} className={cx('flex flex-col gap-1.5', className)}>
      {title && <h2 id={id} className="px-1 text-caption font-semibold uppercase tracking-wide text-ink-muted">{title}</h2>}
      {description && <p className="px-1 text-caption text-ink-muted">{description}</p>}
      <ul className="divide-y divide-line overflow-hidden rounded-lg border border-line bg-surface shadow-card">{children}</ul>
      {footer && <p className="px-1 text-caption text-ink-muted">{footer}</p>}
    </section>
  );
}

/**
 * One row: icon tile, title + description, an optional value (right) and a chevron when it navigates. `to` makes the whole row a link;
 * `onClick` a button; otherwise it is plain (a fact). `trailing` replaces the value (e.g. a Switch or Badge).
 */
export function SettingsRow({ icon, tone, title, description, value, trailing, to, onClick, external }: {
  icon?: LucideIcon; tone?: IconTone; title: ReactNode; description?: ReactNode; value?: ReactNode; trailing?: ReactNode;
  to?: string; onClick?: () => void; external?: boolean;
}) {
  const content = (
    <>
      {icon && <SettingsIcon icon={icon} tone={tone} />}
      <span className="min-w-0 flex-1">
        <span className="block text-sm font-medium text-ink">{title}</span>
        {description && <span className="mt-0.5 block text-caption text-ink-muted">{description}</span>}
      </span>
      {(trailing ?? value) !== undefined && (
        <span className="flex shrink-0 items-center gap-2 text-sm text-ink-muted">{trailing ?? <span className="num">{value}</span>}</span>
      )}
      {(to || onClick) && <ChevronRight className="h-4 w-4 shrink-0 text-ink-subtle" aria-hidden />}
    </>
  );
  const row = 'flex w-full min-w-0 items-center gap-3 px-4 py-3 text-left';
  return (
    <li>
      {to ? (
        <Link to={to} target={external ? '_blank' : undefined} rel={external ? 'noopener' : undefined}
          className={cx(row, 'transition-colors duration-fast hover:bg-surface-2', focusRing, 'focus-visible:-outline-offset-2')}>{content}</Link>
      ) : onClick ? (
        <button type="button" onClick={onClick}
          className={cx(row, 'transition-colors duration-fast hover:bg-surface-2', focusRing, 'focus-visible:-outline-offset-2')}>{content}</button>
      ) : <div className={row}>{content}</div>}
    </li>
  );
}

/** "Quản trị hệ thống" above an admin page title: the way back to the settings overview (/app/admin). */
export function AdminEyebrow() {
  const { t } = useTranslation();
  return <Link to="/app/admin" className={cx('rounded-sm text-caption font-medium text-primary hover:underline', focusRing)}>{t('admin.home.title')}</Link>;
}
