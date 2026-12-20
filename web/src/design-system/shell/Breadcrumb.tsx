import { ChevronRight } from 'lucide-react';
import { Link } from 'react-router';

/** One step of the trail; the last one is the current page (no link, aria-current="page"). */
export type Crumb = { label: string; to?: string };

/** Breadcrumb trail (ADR-109): a nav landmark with an ordered list; long trails scroll horizontally instead of widening the page. */
export function Breadcrumb({ items, label }: { items: Crumb[]; label: string }) {
  if (items.length === 0) return null;
  return (
    <nav aria-label={label} className="min-w-0">
      <ol className="flex min-w-0 items-center gap-1 overflow-x-auto whitespace-nowrap text-xs text-ink-muted [scrollbar-width:none]">
        {items.map((c, i) => {
          const last = i === items.length - 1;
          return (
            <li key={`${i}-${c.label}`} className="flex min-w-0 items-center gap-1">
              {i > 0 && <ChevronRight className="h-3.5 w-3.5 shrink-0 text-ink-subtle" aria-hidden />}
              {last ? (
                <span aria-current="page" className="truncate font-medium text-ink">{c.label}</span>
              ) : c.to ? (
                <Link to={c.to} className="truncate rounded hover:text-ink hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/60">{c.label}</Link>
              ) : (
                <span className="truncate">{c.label}</span>
              )}
            </li>
          );
        })}
      </ol>
    </nav>
  );
}
