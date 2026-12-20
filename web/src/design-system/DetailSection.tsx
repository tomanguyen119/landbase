import { useId, type ReactNode } from 'react';

/**
 * Section and key-value rows of a record quick view (drawer, side panel), laid out like the GIS parcel information panel (ADR-110) so a
 * record reads the same everywhere. Promoted from modules/land in wave 3 (a01-consolidation).
 */
export function DetailSection({ id, title, children }: { id: string; title: string; children: ReactNode }) {
  const headingId = `${useId()}-${id}`;
  return (
    <section aria-labelledby={headingId} className="border-b border-line py-3 last:border-0" data-section={id}>
      <h3 id={headingId} className="mb-1.5 text-caption font-semibold uppercase tracking-wide text-ink-muted">{title}</h3>
      {children}
    </section>
  );
}

/** Label / value pairs; an empty value shows "—" (never an invented value). */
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
