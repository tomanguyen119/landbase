import { Search, X } from 'lucide-react';
import {
  forwardRef, useId, type InputHTMLAttributes, type ReactNode, type SelectHTMLAttributes, type TextareaHTMLAttributes,
} from 'react';
import { useTranslation } from 'react-i18next';
import { DateInput, MonthInput } from './DateInput';
import { cx } from './utils';

/** The one look of a text control: surface, hairline border, radius md, focus ring in the focus token, danger border when invalid. */
export const controlCls =
  'block min-h-9 w-full min-w-0 rounded-md border border-line-strong bg-surface px-3 py-1.5 text-sm text-ink placeholder:text-ink-subtle ' +
  'transition-[border-color,box-shadow] duration-fast ease-standard hover:border-ink-subtle/60 ' +
  'focus:border-focus focus:outline-none focus:ring-2 focus:ring-focus/30 ' +
  'disabled:cursor-not-allowed disabled:bg-surface-2 disabled:text-ink-muted aria-[invalid=true]:border-danger';

type FieldChrome = {
  label: string;
  /** Help text under the control (aria-describedby). */
  hint?: ReactNode;
  error?: string;
  /** Visually hide the label (still read by screen readers). */
  hideLabel?: boolean;
};

/** Label + control + hint + error, wired with ids. `children` receives the props the control must spread. */
export function FormField({ label, hint, error, hideLabel, required, id: idProp, className, children }: FieldChrome & {
  required?: boolean; id?: string; className?: string;
  children: (a: { id: string; 'aria-invalid'?: true; 'aria-describedby'?: string }) => ReactNode;
}) {
  const auto = useId();
  const id = idProp ?? auto;
  const describedBy = [hint ? `${id}-hint` : '', error ? `${id}-err` : ''].filter(Boolean).join(' ') || undefined;
  return (
    <div className={cx('flex min-w-0 flex-col gap-1', className)}>
      <label htmlFor={id} className={cx('text-sm font-medium text-ink', hideLabel && 'sr-only')}>
        {label}
        {required && <span className="ml-0.5 text-danger" aria-hidden>*</span>}
      </label>
      {children({ id, 'aria-invalid': error ? true : undefined, 'aria-describedby': describedBy })}
      {hint && !error && <span id={`${id}-hint`} className="text-caption text-ink-muted">{hint}</span>}
      {hint && error && <span id={`${id}-hint`} className="sr-only">{hint}</span>}
      {error && <span id={`${id}-err`} className="text-caption text-danger-fg">{error}</span>}
    </div>
  );
}

/** Original labelled input (kept as is for 200+ forms): label, input, error. */
export function Field({ label, error, ...rest }: InputHTMLAttributes<HTMLInputElement> & { label: string; error?: string }) {
  const id = useId();
  return (
    <div className="flex flex-col gap-1">
      <label htmlFor={id} className="text-sm font-medium text-ink">
        {label}
      </label>
      {rest.type === 'month' ? (
        // a month reads "Tháng 4/2026" in every browser language, never "April 2026" (ui-polish 2026-12)
        <MonthInput id={id} aria-describedby={error ? `${id}-err` : undefined}
          className="h-9 w-full rounded-md border border-line-strong bg-surface" {...rest} value={rest.value === undefined ? undefined : String(rest.value)} />
      ) : (
        <input
          id={id}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? `${id}-err` : undefined}
          className={controlCls}
          {...rest}
        />
      )}
      {error && (
        <span id={`${id}-err`} className="text-xs text-danger-fg">
          {error}
        </span>
      )}
    </div>
  );
}

export type InputProps = Omit<InputHTMLAttributes<HTMLInputElement>, 'size'> & FieldChrome & {
  /** Content inside the box: before (icon) / after (unit such as "m²", "₫"). */
  prefix?: ReactNode;
  suffix?: ReactNode;
  /** Right-align and use tabular figures (money, areas, coordinates). */
  numeric?: boolean;
};

export const Input = forwardRef<HTMLInputElement, InputProps>(function Input(
  { label, hint, error, hideLabel, prefix, suffix, numeric, className, id, required, ...rest }, ref,
) {
  return (
    <FormField label={label} hint={hint} error={error} hideLabel={hideLabel} required={required} id={id} className={className}>
      {(a) => rest.type === 'month' ? (
        // a month reads "Tháng 4/2026" in every browser language, never "April 2026" – same as Field (ui-polish 2026-12)
        <MonthInput {...a} {...rest} required={required} className={cx(controlCls, 'w-full')}
          value={rest.value === undefined || rest.value === null ? undefined : String(rest.value)} />
      ) : (
        <div className="relative flex items-center">
          {prefix && <span className="pointer-events-none absolute left-3 flex text-ink-subtle [&>svg]:h-4 [&>svg]:w-4">{prefix}</span>}
          <input ref={ref} {...a} {...rest} required={required}
            className={cx(controlCls, prefix ? 'pl-9' : '', suffix ? 'pr-12' : '', numeric && 'num text-right')} />
          {suffix && <span className="pointer-events-none absolute right-3 text-caption text-ink-muted">{suffix}</span>}
        </div>
      )}
    </FormField>
  );
});

export type TextareaProps = TextareaHTMLAttributes<HTMLTextAreaElement> & FieldChrome;
export const Textarea = forwardRef<HTMLTextAreaElement, TextareaProps>(function Textarea(
  { label, hint, error, hideLabel, className, id, required, rows = 3, ...rest }, ref,
) {
  return (
    <FormField label={label} hint={hint} error={error} hideLabel={hideLabel} required={required} id={id} className={className}>
      {(a) => <textarea ref={ref} rows={rows} {...a} {...rest} required={required} className={cx(controlCls, 'resize-y leading-relaxed')} />}
    </FormField>
  );
});

export type SelectOption = { value: string; label: string; disabled?: boolean };
export type SelectProps = Omit<SelectHTMLAttributes<HTMLSelectElement>, 'children'> & FieldChrome & {
  options: SelectOption[];
  /** First empty option ("— Chọn —"); its value is "". */
  placeholder?: string;
};

/** Native select (keyboard, mobile pickers and screen readers for free), restyled. */
export const Select = forwardRef<HTMLSelectElement, SelectProps>(function Select(
  { label, hint, error, hideLabel, className, id, required, options, placeholder, ...rest }, ref,
) {
  return (
    <FormField label={label} hint={hint} error={error} hideLabel={hideLabel} required={required} id={id} className={className}>
      {(a) => (
        <select ref={ref} {...a} {...rest} required={required} className={cx(controlCls, 'appearance-auto pr-8')}>
          {placeholder !== undefined && <option value="">{placeholder}</option>}
          {options.map((o) => <option key={o.value} value={o.value} disabled={o.disabled}>{o.label}</option>)}
        </select>
      )}
    </FormField>
  );
});

export type SearchInputProps = Omit<InputHTMLAttributes<HTMLInputElement>, 'onChange' | 'value' | 'size'> & {
  value: string;
  onChange: (value: string) => void;
  /** Accessible name; defaults to "Tìm kiếm". */
  label?: string;
  /** Shortcut hint shown inside the box (e.g. "⌘K"). */
  shortcut?: string;
};

/** Search box: magnifier, clear button (Esc also clears), role searchbox. */
export const SearchInput = forwardRef<HTMLInputElement, SearchInputProps>(function SearchInput(
  { value, onChange, label, shortcut, className, placeholder, onKeyDown, ...rest }, ref,
) {
  const { t } = useTranslation();
  const name = label ?? t('ds.search.label');
  return (
    <div className={cx('relative flex min-w-0 items-center', className)}>
      <Search className="pointer-events-none absolute left-3 h-4 w-4 text-ink-subtle" aria-hidden />
      <input
        ref={ref}
        type="search"
        role="searchbox"
        aria-label={name}
        placeholder={placeholder ?? t('ds.search.placeholder')}
        {...rest}
        value={value}
        onChange={(e) => onChange(e.target.value)}
        onKeyDown={(e) => {
          if (e.key === 'Escape' && value) { e.preventDefault(); e.stopPropagation(); onChange(''); }
          onKeyDown?.(e);
        }}
        className={cx(controlCls, 'rounded-full bg-surface-2 pl-9 [&::-webkit-search-cancel-button]:hidden', value || shortcut ? 'pr-9' : '', 'border-transparent focus:bg-surface')}
      />
      {value ? (
        <button type="button" aria-label={t('ds.search.clear')} onClick={() => onChange('')}
          className="absolute right-2 rounded-full p-1 text-ink-subtle hover:bg-line hover:text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-focus">
          <X className="h-3.5 w-3.5" aria-hidden />
        </button>
      ) : shortcut ? (
        <kbd className="pointer-events-none absolute right-3 rounded-sm border border-line px-1 text-footnote text-ink-subtle">{shortcut}</kbd>
      ) : null}
    </div>
  );
});

export type DatePickerProps = Omit<InputHTMLAttributes<HTMLInputElement>, 'type' | 'value' | 'onChange' | 'min' | 'max'> & FieldChrome & {
  /** ISO date yyyy-mm-dd, or "" when empty. */
  value: string;
  onChange: (iso: string) => void;
  min?: string;
  max?: string;
};

/**
 * Date field, always shown as dd/mm/yyyy whatever the browser language (08 §8.4) – a {@link DateInput} inside the Field chrome; the calendar
 * button opens the browser's own picker. The value stays ISO yyyy-mm-dd ("" when empty) and `onChange` receives the ISO string, so the payload
 * never changes. Text that is not a full valid date (or is outside min / max) is not reported and reverts on blur.
 */
export const DatePicker = forwardRef<HTMLInputElement, DatePickerProps>(function DatePicker(
  { label, hint, error, hideLabel, className, id, required, value, onChange, ...rest }, ref,
) {
  const { t } = useTranslation();
  return (
    <FormField label={label} hint={hint ?? t('ds.date.hint')} error={error} hideLabel={hideLabel} required={required} id={id} className={className}>
      {(a) => (
        <DateInput ref={ref} {...a} {...rest} required={required} value={value}
          onChange={(e) => onChange(e.target.value)} className={cx(controlCls, 'num')} />
      )}
    </FormField>
  );
});

/** Checkbox with label and optional description; supports the indeterminate state (select-all). */
export const Checkbox = forwardRef<HTMLInputElement, Omit<InputHTMLAttributes<HTMLInputElement>, 'type'> & {
  label: ReactNode; description?: ReactNode; indeterminate?: boolean;
}>(function Checkbox({ label, description, indeterminate, className, id: idProp, ...rest }, ref) {
  const auto = useId();
  const id = idProp ?? auto;
  return (
    <div className={cx('flex items-start gap-2', className)}>
      <input
        ref={(el) => {
          if (el) el.indeterminate = !!indeterminate;
          if (typeof ref === 'function') ref(el); else if (ref) ref.current = el;
        }}
        id={id}
        type="checkbox"
        aria-describedby={description ? `${id}-desc` : undefined}
        aria-checked={indeterminate ? 'mixed' : undefined}
        {...rest}
        className="mt-0.5 h-4 w-4 shrink-0 cursor-pointer rounded-sm border-line-strong accent-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus disabled:cursor-not-allowed"
      />
      <span className="min-w-0">
        <label htmlFor={id} className="cursor-pointer text-sm text-ink">{label}</label>
        {description && <span id={`${id}-desc`} className="block text-caption text-ink-muted">{description}</span>}
      </span>
    </div>
  );
});

/** On / off switch (role="switch"): Space / Enter toggle; the label says what is switched. */
export function Switch({ checked, onChange, label, description, disabled, hideLabel, size = 'md', id: idProp }: {
  checked: boolean; onChange: (checked: boolean) => void; label: string; description?: ReactNode; disabled?: boolean; hideLabel?: boolean;
  size?: 'sm' | 'md'; id?: string;
}) {
  const auto = useId();
  const id = idProp ?? auto;
  const track = size === 'sm' ? 'h-4 w-7' : 'h-5 w-9';
  const knob = size === 'sm' ? 'h-3 w-3' : 'h-4 w-4';
  const shift = size === 'sm' ? 'translate-x-3' : 'translate-x-4';
  return (
    <div className="flex items-start gap-3">
      <button
        id={id}
        type="button"
        role="switch"
        aria-checked={checked}
        aria-label={hideLabel ? label : undefined}
        aria-labelledby={hideLabel ? undefined : `${id}-label`}
        aria-describedby={description ? `${id}-desc` : undefined}
        disabled={disabled}
        onClick={() => onChange(!checked)}
        className={cx('relative inline-flex shrink-0 items-center rounded-full p-0.5 transition-colors duration-base ease-standard disabled:cursor-not-allowed disabled:opacity-60',
          'focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus',
          track, checked ? 'bg-primary' : 'bg-line-strong')}
      >
        <span aria-hidden className={cx('rounded-full bg-surface shadow-card transition-transform duration-base ease-standard', knob, checked && shift)} />
      </button>
      {!hideLabel && (
        <span className="min-w-0">
          <span id={`${id}-label`} className="block text-sm text-ink" onClick={() => !disabled && onChange(!checked)}>{label}</span>
          {description && <span id={`${id}-desc`} className="block text-caption text-ink-muted">{description}</span>}
        </span>
      )}
    </div>
  );
}
