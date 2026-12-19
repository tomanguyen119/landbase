import { useQuery } from '@tanstack/react-query';
import { Loader2, X } from 'lucide-react';
import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../platform/http/errorMessage';
import { isHttpError } from '../platform/http/errors';

const cx = (...c: Array<string | false | null | undefined>) => c.filter(Boolean).join(' ');

/** One choice: the value that is submitted (an id, or a code) plus what the user reads – code, name and an optional hint (status, masked phone…). */
export type ComboOption<V extends string | number = number, D = unknown> = { value: V; code?: string | null; label: string; hint?: string | null; data?: D };
export type ComboPage<V extends string | number = number, D = unknown> = { items: ComboOption<V, D>[]; total?: number };

export type ComboboxProps<V extends string | number = number, D = unknown> = {
  label: string;
  value: V | null;
  onChange: (value: V | null, option: ComboOption<V, D> | null) => void;
  /** Search the server; `q` is the debounced, trimmed text (may be empty when minChars is 0). */
  load: (q: string, signal: AbortSignal) => Promise<ComboPage<V, D>>;
  /** Cache key of this source and its filters (the search text is appended). */
  queryKey: readonly unknown[];
  /** Display of the current value when the caller already knows it (e.g. the name returned with a saved record). */
  selected?: ComboOption<V, D> | null;
  /** Load the display of a value set from outside (edit forms); without it an unknown value shows as "#id". */
  resolve?: (value: V, signal: AbortSignal) => Promise<ComboOption<V, D> | null>;
  minChars?: number;
  debounceMs?: number;
  placeholder?: string;
  required?: boolean;
  disabled?: boolean;
  name?: string;
  id?: string;
  hideLabel?: boolean;
  className?: string;
  /** Free text accepted as a value (cost codes): the typed text becomes an extra option "Dùng …". */
  allowCustom?: (q: string) => V | null;
  /**
   * What to show when the caller may not search this list (403): 'id' – a plain number box as before the picker, so nobody loses a feature;
   * 'text' – a plain text box; false – only the error.
   */
  fallback?: 'id' | 'text' | false;
};

/** Debounced copy of a value. */
export function useDebounced<T>(value: T, ms: number) {
  const [v, setV] = useState(value);
  useEffect(() => {
    if (ms <= 0) { setV(value); return; }
    const h = setTimeout(() => setV(value), ms);
    return () => clearTimeout(h);
  }, [value, ms]);
  return ms <= 0 ? value : v;
}

export const optionText = (o: { code?: string | null; label: string }) => (o.code && o.label ? `${o.code} – ${o.label}` : o.code || o.label);

/**
 * Searchable picker (ADR-105) following the WAI-ARIA combobox pattern: type to search (debounced, server-side), ↑/↓ to move, Enter to choose,
 * Esc to close, a clear button, loading / empty / error states. The submitted value stays an id (or code) – the payload of a form never changes.
 */
export function Combobox<V extends string | number = number, D = unknown>(p: ComboboxProps<V, D>) {
  const { t } = useTranslation();
  const auto = useId();
  const inputId = p.id ?? `${auto}-input`;
  const listId = `${auto}-list`;
  const inputRef = useRef<HTMLInputElement>(null);
  const [query, setQuery] = useState<string | null>(null);
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(-1);
  const [picked, setPicked] = useState<ComboOption<V, D> | null>(null);
  const [forbidden, setForbidden] = useState(false);
  const minChars = p.minChars ?? 0;
  const typedNow = (query ?? '').trim();
  const q = useDebounced(typedNow, p.debounceMs ?? 250);
  // Search only the settled text: no request for every keystroke, nor for the stale text while the user is still typing.
  const settled = q === typedNow;
  const enough = typedNow.length >= minChars;

  const search = useQuery({
    queryKey: [...p.queryKey, 'combobox', q],
    enabled: open && settled && enough && !p.disabled && !forbidden,
    staleTime: 30_000,
    retry: (n, e) => !(isHttpError(e) && e.status < 500) && n < 1,
    queryFn: ({ signal }) => p.load(q, signal),
  });
  const known = (picked && picked.value === p.value ? picked : null) ?? (p.selected && p.selected.value === p.value ? p.selected : null);
  const resolved = useQuery({
    queryKey: [...p.queryKey, 'combobox-resolve', p.value],
    enabled: p.value !== null && !known && !!p.resolve && !forbidden,
    staleTime: 60_000,
    retry: false,
    queryFn: ({ signal }) => p.resolve!(p.value as V, signal),
  });
  useEffect(() => {
    if (isHttpError(search.error) && search.error.status === 403 && p.fallback !== false) setForbidden(true);
  }, [search.error, p.fallback]);

  const current = known ?? resolved.data ?? null;
  const display = p.value === null ? '' : current ? optionText(current) : typeof p.value === 'number' ? `#${p.value}` : String(p.value);

  const items = search.data?.items ?? [];
  const typed = (query ?? '').trim();
  const customValue = p.allowCustom && typed ? p.allowCustom(typed) : null;
  const custom: ComboOption<V, D> | null = customValue !== null && !items.some((o) => o.value === customValue)
    ? { value: customValue, label: t('pickers.useTyped', { text: typed }) } : null;
  const options = custom ? [...items, custom] : items;

  const close = () => { setOpen(false); setActive(-1); setQuery(null); };
  const choose = (o: ComboOption<V, D>) => {
    const real = o === custom ? { value: o.value, code: String(o.value), label: '' } : o;
    setPicked(real);
    p.onChange(real.value, real);
    close();
  };
  const clear = () => { setPicked(null); p.onChange(null, null); setQuery(null); inputRef.current?.focus(); };

  const onKey = (e: KeyboardEvent<HTMLInputElement>) => {
    switch (e.key) {
      case 'ArrowDown':
        e.preventDefault();
        if (!open) { setOpen(true); setActive(0); } else setActive((a) => Math.min(a + 1, options.length - 1));
        break;
      case 'ArrowUp':
        e.preventDefault();
        if (open) setActive((a) => Math.max(a - 1, 0));
        break;
      case 'Home':
      case 'End':
        if (open && options.length > 0) { e.preventDefault(); setActive(e.key === 'Home' ? 0 : options.length - 1); }
        break;
      case 'Enter':
        if (open) {
          e.preventDefault();
          const o = options[active] ?? (options.length === 1 ? options[0] : undefined);
          if (o) choose(o);
        }
        break;
      case 'Escape':
        if (open || query !== null) { e.preventDefault(); e.stopPropagation(); close(); }
        break;
      case 'Tab':
        if (open) close();
        break;
    }
  };

  const labelCls = cx('text-sm font-medium', p.hideLabel && 'sr-only');
  const boxCls = 'w-full rounded-md border border-line-strong bg-surface px-3 py-1.5 text-sm text-ink focus:outline focus:outline-2 focus:outline-primary';

  if (forbidden && p.fallback !== false) {
    const isId = (p.fallback ?? 'id') === 'id';
    return (
      <div className={cx('flex flex-col gap-1', p.className)}>
        <label htmlFor={inputId} className={labelCls}>{p.label}</label>
        <input id={inputId} name={p.name} className={boxCls} inputMode={isId ? 'numeric' : undefined} required={p.required} disabled={p.disabled}
          aria-describedby={`${inputId}-fb`} value={p.value === null ? '' : String(p.value)}
          onChange={(e) => {
            const s = isId ? e.target.value.replace(/\D/g, '') : e.target.value;
            const v = (s === '' ? null : isId ? Number(s) : s) as V | null;
            p.onChange(v, null);
          }} />
        <span id={`${inputId}-fb`} className="text-xs text-ink-muted">{t(isId ? 'pickers.forbiddenId' : 'pickers.forbiddenText')}</span>
      </div>
    );
  }

  const showList = open && !p.disabled;
  const status = !enough ? t('pickers.minChars', { n: minChars })
    : !settled || (search.isFetching && !search.data) ? t('pickers.loading')
    : search.isError ? `${t('pickers.error')}: ${errorMessage(search.error)}`
    : search.data && options.length === 0 ? t('pickers.empty')
    : search.data && search.data.total !== undefined && search.data.total > items.length ? t('pickers.more', { shown: items.length, total: search.data.total })
    : null;

  return (
    <div className={cx('relative flex flex-col gap-1', p.className)}>
      <label htmlFor={inputId} className={labelCls}>{p.label}</label>
      <div className="relative">
        <input
          ref={inputRef}
          id={inputId}
          role="combobox"
          aria-expanded={showList}
          aria-controls={listId}
          aria-autocomplete="list"
          aria-required={p.required || undefined}
          aria-activedescendant={showList && active >= 0 && options[active] ? `${listId}-${active}` : undefined}
          autoComplete="off"
          disabled={p.disabled}
          placeholder={p.placeholder ?? t('pickers.placeholder')}
          className={cx(boxCls, 'pr-14')}
          value={query ?? display}
          onFocus={(e) => e.currentTarget.select()}
          onChange={(e) => { setQuery(e.target.value); setOpen(true); setActive(0); }}
          onClick={() => !open && setOpen(true)}
          onKeyDown={onKey}
          onBlur={close}
        />
        <span className="absolute inset-y-0 right-1 flex items-center gap-0.5">
          {(search.isFetching || (open && !settled)) && <Loader2 className="h-4 w-4 animate-spin text-ink-muted" aria-hidden />}
          {p.value !== null && !p.disabled && (
            <button type="button" aria-label={t('pickers.clear', { label: p.label })} className="rounded p-1 text-ink-muted hover:bg-surface-2"
              onMouseDown={(e) => e.preventDefault()} onClick={clear}>
              <X className="h-3.5 w-3.5" aria-hidden />
            </button>
          )}
        </span>
        {/* Native form support: name / required travel with the chosen value, not the search text. */}
        <input type="text" tabIndex={-1} aria-hidden className="sr-only" name={p.name} required={p.required} value={p.value === null ? '' : String(p.value)}
          onChange={() => {}} />
      </div>
      {showList && (
        <div className="absolute left-0 right-0 top-full z-40 mt-1 max-h-72 overflow-y-auto rounded-md border border-line bg-surface shadow-lg">
          <ul id={listId} role="listbox" aria-label={p.label}>
            {options.map((o, i) => (
              <li key={`${String(o.value)}-${i}`} id={`${listId}-${i}`} role="option" aria-selected={o.value === p.value}
                className={cx('cursor-pointer px-3 py-1.5 text-sm', i === active && 'bg-primary-soft', o.value === p.value && 'font-medium')}
                onMouseDown={(e) => e.preventDefault()} onMouseEnter={() => setActive(i)} onClick={() => choose(o)}>
                {o.code && <span className="mr-2 font-mono text-xs">{o.code}</span>}
                <span>{o.label}</span>
                {o.hint && <span className="ml-2 text-xs text-ink-muted">{o.hint}</span>}
              </li>
            ))}
          </ul>
          {status && <div role="status" className={cx('px-3 py-1.5 text-xs', search.isError ? 'text-danger-fg' : 'text-ink-muted')}>{status}</div>}
        </div>
      )}
    </div>
  );
}
