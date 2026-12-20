import { CalendarDays } from 'lucide-react';
import { useEffect, useId, useRef, useState, type InputHTMLAttributes } from 'react';

const cx = (...c: Array<string | false | null | undefined>) => c.filter(Boolean).join(' ');

/** "2026-04-24" → "24/04/2026"; anything else → "". */
export function isoToDisplay(iso: string | null | undefined): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso ?? '');
  return m ? `${m[3]}/${m[2]}/${m[1]}` : '';
}

/** "24/04/2026" (also "24-4-2026", "24.04.2026") → "2026-04-24" when it is a real calendar day; null otherwise. */
export function displayToIso(text: string): string | null {
  const m = /^(\d{1,2})[/.-](\d{1,2})[/.-](\d{4})$/.exec(text.trim());
  if (!m) return null;
  const d = Number(m[1]), mo = Number(m[2]), y = Number(m[3]);
  const dt = new Date(Date.UTC(y, mo - 1, d));
  if (y < 1900 || dt.getUTCFullYear() !== y || dt.getUTCMonth() !== mo - 1 || dt.getUTCDate() !== d) return null;
  return `${y}-${String(mo).padStart(2, '0')}-${String(d).padStart(2, '0')}`;
}

/** Typing help: digits only get the slashes inserted ("24042026" → "24/04/2026"); text with separators is left as typed. */
export function maskDate(text: string): string {
  if (/[^\d]/.test(text)) return text.slice(0, 10);
  const d = text.slice(0, 8);
  return d.length > 4 ? `${d.slice(0, 2)}/${d.slice(2, 4)}/${d.slice(4)}` : d.length > 2 ? `${d.slice(0, 2)}/${d.slice(2)}` : d;
}

const valueSetter = typeof window === 'undefined' ? undefined : Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value')?.set;

type Props = Omit<InputHTMLAttributes<HTMLInputElement>, 'type' | 'value' | 'defaultValue'> & { value?: string | null };

/**
 * Date input in the Vietnamese order (08 §8.4: dd/MM/yyyy) whatever the browser's language – the native `type=date` follows the OS locale and
 * shows "mm/dd/yyyy" on an English system. A drop-in for `<input type="date">`: the value stays ISO "yyyy-MM-dd", and `onChange` receives a
 * real change event from a hidden native date input (so `e.target.value`, `name`, `min` / `max` and forms behave as before). The calendar
 * button opens the browser's own picker. Text that is not a full valid date is kept while typing and reverts on blur.
 */
export function DateInput({ value, onChange, onBlur, className, min, max, required, disabled, name, form, ...rest }: Props) {
  const iso = value ?? '';
  const native = useRef<HTMLInputElement>(null);
  const [text, setText] = useState(isoToDisplay(iso));
  useEffect(() => setText(isoToDisplay(iso)), [iso]);

  const commit = (next: string) => {
    const el = native.current;
    if (!el || !valueSetter || next === iso) return;
    valueSetter.call(el, next);
    el.dispatchEvent(new Event('input', { bubbles: true }));
  };
  const inRange = (v: string) => (!min || v >= String(min)) && (!max || v <= String(max));
  const sized = /(^|\s)(w-|min-w-|flex-1)/.test(className ?? '');
  const full = /(^|\s)w-full(\s|$)/.test(className ?? '');

  return (
    <span className={cx('relative inline-flex align-middle', full && 'w-full', !sized && 'w-36')}>
      <input {...rest} type="text" inputMode="numeric" autoComplete="off" placeholder="dd/mm/yyyy" maxLength={10} disabled={disabled} required={required}
        value={text} className={cx(className, 'w-full pr-8 tabular-nums')}
        aria-invalid={rest['aria-invalid'] ?? (text !== '' && displayToIso(text) === null ? true : undefined)}
        onChange={(e) => {
          const t = maskDate(e.target.value);
          setText(t);
          if (t === '') commit('');
          const v = displayToIso(t);
          if (v && inRange(v)) commit(v);
        }}
        onBlur={(e) => { setText(isoToDisplay(native.current?.value ?? iso)); onBlur?.(e); }} />
      <button type="button" tabIndex={-1} aria-hidden disabled={disabled}
        className="absolute inset-y-0 right-0 flex w-8 items-center justify-center rounded-r-lg text-ink-subtle transition-colors hover:text-ink disabled:opacity-50"
        onClick={() => { const el = native.current; try { el?.showPicker(); } catch { el?.focus(); } }}>
        <CalendarDays className="h-4 w-4" />
      </button>
      <input ref={native} type="date" tabIndex={-1} aria-hidden name={name} form={form} value={iso} min={min} max={max} disabled={disabled}
        onChange={onChange} className="pointer-events-none absolute bottom-0 right-0 h-px w-px opacity-0" />
    </span>
  );
}

/** `Field` for dates: the same label / error layout as the design-system Field, with a {@link DateInput}. */
export function DateField({ label, error, className, ...rest }: Props & { label: string; error?: string }) {
  const id = useId();
  return (
    <div className="flex flex-col gap-1">
      <label htmlFor={id} className="text-sm font-medium text-ink">{label}</label>
      <DateInput id={id} aria-invalid={error ? true : undefined} aria-describedby={error ? `${id}-err` : undefined}
        className={cx('h-9 w-full rounded-lg border border-line-strong bg-surface px-3 text-sm text-ink placeholder:text-ink-subtle', className)} {...rest} />
      {error && <span id={`${id}-err`} className="text-xs text-danger-fg">{error}</span>}
    </div>
  );
}

/** `<input>` whose type is decided at run time (filters, rule values): a date becomes a {@link DateInput}, anything else stays native. */
export function TypedInput({ type, value, ...rest }: InputHTMLAttributes<HTMLInputElement>) {
  if (type === 'date') return <DateInput {...rest} value={value === undefined || value === null ? '' : String(value)} />;
  return <input {...rest} type={type} value={value} />;
}
