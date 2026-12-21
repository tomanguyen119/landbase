import { CalendarDays, ChevronLeft, ChevronRight } from 'lucide-react';
import { forwardRef, useEffect, useId, useRef, useState, type InputHTMLAttributes } from 'react';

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
export const DateInput = forwardRef<HTMLInputElement, Props>(function DateInput(
  { value, onChange, onBlur, className, min, max, required, disabled, name, form, ...rest }, ref,
) {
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
      <input ref={ref} {...rest} type="text" inputMode="numeric" autoComplete="off" placeholder="dd/mm/yyyy" maxLength={10} disabled={disabled} required={required}
        value={text} className={cx(className, 'w-full pr-8 tabular-nums')}
        aria-invalid={rest['aria-invalid'] ?? (text !== '' && displayToIso(text) === null ? true : undefined)}
        onChange={(e) => {
          // a pasted / autofilled ISO date ("2026-12-20") is shown in the Vietnamese order
          const typed = e.target.value.trim();
          const t = /^\d{4}-\d{2}-\d{2}$/.test(typed) && isoToDisplay(typed) ? isoToDisplay(typed) : maskDate(e.target.value);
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
});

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

/** "2026-04" → "Tháng 4/2026"; anything else → "". */
export function monthLabel(ym: string | null | undefined): string {
  const m = /^(\d{4})-(\d{2})$/.exec(ym ?? '');
  return m ? `Tháng ${Number(m[2])}/${m[1]}` : '';
}

/** "2026-04" moved by n months ("2026-12" + 1 → "2027-01"). */
export function shiftMonth(ym: string, n: number): string {
  const m = /^(\d{4})-(\d{2})$/.exec(ym);
  if (!m) return ym;
  const k = Number(m[1]) * 12 + Number(m[2]) - 1 + n;
  return `${Math.floor(k / 12)}-${String((k % 12) + 1).padStart(2, '0')}`;
}

/**
 * Month input that reads "Tháng 4/2026" whatever the browser's language (the native `type=month` shows "April 2026" on an English system).
 * A drop-in for `<input type="month">`: the value stays "yyyy-MM" and `onChange` receives a real change event from a hidden native month input.
 * ‹ › step one month; the label opens the browser's own month picker. The label button comes first in the DOM, so a wrapping <label> opens
 * the picker rather than stepping a month.
 */
export function MonthInput({ value, onChange, className, min, max, required, disabled, name, form, id, ...rest }: Props) {
  const ym = value ?? '';
  const native = useRef<HTMLInputElement>(null);
  const commit = (next: string) => {
    const el = native.current;
    if (!el || !valueSetter || next === ym || (min && next < String(min)) || (max && next > String(max))) return;
    valueSetter.call(el, next);
    el.dispatchEvent(new Event('input', { bubbles: true }));
  };
  const step = 'flex w-7 shrink-0 items-center justify-center text-ink-subtle transition-colors hover:text-ink disabled:opacity-40';
  const sized = /(^|\s)(w-|min-w-|flex-1)/.test(className ?? '');
  return (
    <span className={cx('relative inline-flex items-stretch overflow-hidden align-middle', className, '!p-0 shrink-0', !sized && 'w-48')}>
      <button {...(rest as InputHTMLAttributes<HTMLButtonElement>)} id={id} type="button" disabled={disabled}
        className="order-2 flex min-w-0 flex-1 items-center justify-center gap-1.5 text-sm tabular-nums text-ink"
        onClick={() => { const el = native.current; try { el?.showPicker(); } catch { el?.focus(); } }}>
        <CalendarDays className="h-3.5 w-3.5 shrink-0 text-ink-subtle" aria-hidden />
        <span className={cx('truncate', !ym && 'text-ink-subtle')}>{monthLabel(ym) || 'Chọn tháng'}</span>
      </button>
      <button type="button" className={cx(step, 'order-1')} disabled={disabled || !ym} aria-label="Tháng trước" onClick={() => commit(shiftMonth(ym, -1))}>
        <ChevronLeft className="h-4 w-4" aria-hidden /></button>
      <button type="button" className={cx(step, 'order-3')} disabled={disabled || !ym} aria-label="Tháng sau" onClick={() => commit(shiftMonth(ym, 1))}>
        <ChevronRight className="h-4 w-4" aria-hidden /></button>
      <input ref={native} type="month" tabIndex={-1} aria-hidden name={name} form={form} value={ym} min={min} max={max} disabled={disabled} required={required}
        onChange={onChange} className="pointer-events-none absolute bottom-0 left-1/2 h-px w-px opacity-0" />
    </span>
  );
}

/** `<input>` whose type is decided at run time (filters, rule values): a date becomes a {@link DateInput}, anything else stays native. */
export function TypedInput({ type, value, ...rest }: InputHTMLAttributes<HTMLInputElement>) {
  if (type === 'date') return <DateInput {...rest} value={value === undefined || value === null ? '' : String(value)} />;
  if (type === 'month') return <MonthInput {...rest} value={value === undefined || value === null ? '' : String(value)} />;
  return <input {...rest} type={type} value={value} />;
}
