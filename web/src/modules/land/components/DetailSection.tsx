import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

/**
 * Section / key-value rows of a record quick view, laid out like the GIS parcel information panel (ADR-110) so a parcel reads the same on the
 * map and in the register. Local to the land module (a module never imports another module's code) – candidate for promotion to the design system.
 */
export function DetailSection({ id, title, children }: { id: string; title: string; children: ReactNode }) {
  return (
    <section aria-labelledby={`land-detail-${id}`} className="border-b border-line py-3 last:border-0" data-section={id}>
      <h3 id={`land-detail-${id}`} className="mb-1.5 text-caption font-semibold uppercase tracking-wide text-ink-muted">{title}</h3>
      {children}
    </section>
  );
}

export function DetailRows({ rows }: { rows: [string, ReactNode][] }) {
  return (
    <dl className="grid grid-cols-[minmax(7rem,auto)_1fr] gap-x-3 gap-y-1 text-sm">
      {rows.map(([k, v]) => (
        <div key={k} className="contents">
          <dt className="text-ink-muted">{k}</dt>
          <dd className="min-w-0 break-words text-ink">{v === null || v === undefined || v === '' ? '—' : v}</dd>
        </div>
      ))}
    </dl>
  );
}

/** Where the values come from (source data, never inferred). */
export const SourceNote = ({ children }: { children: ReactNode }) => <p className="mt-1.5 text-footnote text-ink-subtle">{children}</p>;

/** Honest "no data" line with the reason (no API yet, no permission, nothing recorded). */
export function NoData({ reason }: { reason: ReactNode }) {
  const { t } = useTranslation();
  return <p className="text-sm text-ink-muted" data-nodata><span className="font-medium">{t('land.detail.noData')}</span> – {reason}</p>;
}
