import type { ReactNode } from 'react';
import { Avatar, cx } from '../../../design-system';

export type ContactLine = { key: string; icon?: ReactNode; label: string; value: ReactNode };

/**
 * Contact card for agency partners (wave 2). Same component as modules/crm/components/ContactCard (modules may not import each other,
 * 08 §8.1) – both are proposed for promotion to the design system as one component: avatar initials, name, a code / type line, status badges and the
 * contact lines exactly as the API returns them (masked values stay masked – revealing is the caller's job).
 */
export function ContactCard({ name, subtitle, badges, lines, actions, className }: {
  name: string; subtitle?: ReactNode; badges?: ReactNode; lines?: ContactLine[]; actions?: ReactNode; className?: string;
}) {
  return (
    <section aria-label={name} className={cx('flex min-w-0 flex-col gap-4 rounded-lg border border-line bg-surface p-4 shadow-card sm:flex-row sm:items-start', className)}>
      <Avatar name={name} size="lg" />
      <div className="flex min-w-0 flex-1 flex-col gap-3">
        <div className="flex flex-wrap items-start justify-between gap-2">
          <div className="min-w-0">
            <p className="truncate text-headline text-ink">{name}</p>
            {subtitle && <p className="text-caption text-ink-muted">{subtitle}</p>}
          </div>
          {badges && <div className="flex flex-wrap items-center gap-1.5">{badges}</div>}
        </div>
        {lines && lines.length > 0 && (
          <dl className="grid grid-cols-1 gap-x-6 gap-y-2 text-sm sm:grid-cols-2">
            {lines.map((l) => (
              <div key={l.key} className="flex min-w-0 items-start gap-2">
                {l.icon && <span aria-hidden className="mt-0.5 text-ink-subtle [&>svg]:h-4 [&>svg]:w-4">{l.icon}</span>}
                <div className="min-w-0">
                  <dt className="text-caption text-ink-muted">{l.label}</dt>
                  <dd className="break-words text-ink">{l.value}</dd>
                </div>
              </div>
            ))}
          </dl>
        )}
        {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
      </div>
    </section>
  );
}

/** Partner as people recognise it: avatar initials, name and code. */
export function PartnerCell({ name, code }: { name: string; code: string }) {
  return (
    <span className="flex min-w-0 items-center gap-2">
      <Avatar name={name} size="sm" />
      <span className="min-w-0">
        <span className="block truncate text-ink">{name}</span>
        <span className="num block truncate text-caption text-ink-muted">{code}</span>
      </span>
    </span>
  );
}
