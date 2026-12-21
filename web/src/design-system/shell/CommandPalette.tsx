import { CornerDownLeft, Search } from 'lucide-react';
import type { IconComponent } from '../icons/createLcIcon';
import { useEffect, useId, useRef, useState } from 'react';
import { cx } from '../index';

/** One choice of the palette: a menu destination or an existing quick action (already permission-filtered and translated). */
export type PaletteEntry = { id: string; label: string; hint?: string; icon: IconComponent; run: () => void };
export type PaletteSection = { id: string; label: string; entries: PaletteEntry[] };

/**
 * Command palette (Ctrl/⌘ + K, ADR-109). Controlled: the caller filters the sections for the query (menu search is accent-insensitive).
 * Keyboard: ↑ / ↓ move, Enter opens, Esc closes; focus returns to where it was. Tab stays in the dialog (only the input is tabbable).
 */
export function CommandPalette({ open, onClose, query, onQueryChange, sections, title, placeholder, empty, footer }: {
  open: boolean;
  onClose: () => void;
  query: string;
  onQueryChange: (q: string) => void;
  sections: PaletteSection[];
  title: string;
  placeholder: string;
  empty: string;
  footer?: string;
}) {
  const input = useRef<HTMLInputElement>(null);
  const list = useRef<HTMLDivElement>(null);
  const returnTo = useRef<HTMLElement | null>(null);
  const [active, setActive] = useState(0);
  const base = useId();
  const flat = sections.flatMap((s) => s.entries);

  useEffect(() => {
    if (!open) return;
    returnTo.current = document.activeElement as HTMLElement | null;
    input.current?.focus();
    return () => returnTo.current?.focus?.();
  }, [open]);
  useEffect(() => setActive(0), [query, open]);
  useEffect(() => {
    list.current?.querySelector('[aria-selected="true"]')?.scrollIntoView?.({ block: 'nearest' });
  }, [active]);

  if (!open) return null;
  const optionId = (i: number) => `${base}-o${i}`;
  const choose = (e: PaletteEntry | undefined) => {
    if (!e) return;
    onClose();
    e.run();
  };
  const onKeyDown = (e: React.KeyboardEvent) => {
    if (e.key === 'ArrowDown') { e.preventDefault(); setActive((a) => (flat.length ? (a + 1) % flat.length : 0)); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); setActive((a) => (flat.length ? (a - 1 + flat.length) % flat.length : 0)); }
    else if (e.key === 'Enter') { e.preventDefault(); choose(flat[active]); }
    else if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); onClose(); }
    else if (e.key === 'Tab') e.preventDefault();
  };

  let index = -1;
  return (
    <div className="fixed inset-0 z-[60] flex items-start justify-center bg-ink/20 p-3 pt-[10vh] backdrop-blur-sm dark:bg-black/50"
      onMouseDown={(e) => { if (e.target === e.currentTarget) onClose(); }}>
      <div role="dialog" aria-modal="true" aria-label={title} onKeyDown={onKeyDown}
        className="flex max-h-[70vh] w-full max-w-xl flex-col overflow-hidden rounded-2xl border border-line bg-surface text-ink shadow-2xl">
        <div className="flex items-center gap-2 border-b border-line px-4">
          <Search className="h-4 w-4 shrink-0 text-ink-subtle" aria-hidden />
          <input
            ref={input}
            role="combobox"
            aria-expanded="true"
            aria-controls={`${base}-list`}
            aria-activedescendant={flat.length ? optionId(active) : undefined}
            aria-autocomplete="list"
            aria-label={placeholder}
            placeholder={placeholder}
            value={query}
            onChange={(e) => onQueryChange(e.target.value)}
            className="h-12 w-full min-w-0 bg-transparent text-[15px] outline-none placeholder:text-ink-subtle"
          />
          <kbd className="shrink-0 rounded border border-line px-1.5 text-[10px] font-medium text-ink-subtle">Esc</kbd>
        </div>
        <div ref={list} id={`${base}-list`} role="listbox" aria-label={title} className="min-h-0 flex-1 overflow-y-auto p-2">
          {flat.length === 0 && <p className="px-3 py-6 text-center text-sm text-ink-muted">{empty}</p>}
          {sections.filter((s) => s.entries.length > 0).map((s) => (
            <div key={s.id} role="group" aria-label={s.label} className="mb-1">
              <p className="px-3 pb-1 pt-2 text-xs font-semibold text-ink-subtle" aria-hidden>{s.label}</p>
              {s.entries.map((e) => {
                index += 1;
                const i = index;
                const selected = i === active;
                return (
                  <div
                    key={e.id}
                    id={optionId(i)}
                    role="option"
                    aria-selected={selected}
                    onMouseMove={() => setActive(i)}
                    onClick={() => choose(e)}
                    className={cx('flex cursor-pointer items-center gap-3 rounded-lg px-3 py-2 text-sm', selected ? 'bg-primary-soft text-primary-dark dark:text-ink' : 'text-ink')}
                  >
                    <e.icon className="h-4 w-4 shrink-0 opacity-80" aria-hidden />
                    <span className="min-w-0 flex-1 truncate">{e.label}</span>
                    {e.hint && <span className="hidden shrink-0 truncate text-xs text-ink-subtle sm:inline">{e.hint}</span>}
                    {selected && <CornerDownLeft className="h-3.5 w-3.5 shrink-0 text-ink-subtle" aria-hidden />}
                  </div>
                );
              })}
            </div>
          ))}
        </div>
        {footer && <div className="border-t border-line px-4 py-2 text-xs text-ink-subtle">{footer}</div>}
      </div>
    </div>
  );
}
