import { useId } from 'react';
import { cx } from './utils';

export type ToggleOption = { value: string; label: string; tone?: 'success' | 'danger' | 'neutral' };
const checkedTone = {
  success: 'peer-checked:border-success peer-checked:bg-success-soft peer-checked:text-success-fg',
  danger: 'peer-checked:border-danger peer-checked:bg-danger-soft peer-checked:text-danger-fg',
  neutral: 'peer-checked:border-primary peer-checked:bg-primary-soft peer-checked:text-primary-dark dark:peer-checked:text-ink',
};

/**
 * Large toggles for one choice (promoted from modules/handover in wave 3, a01-consolidation; native radio buttons: arrow keys, screen readers and 44 px touch targets for free). The colour follows the
 * meaning, the text always says it.
 */
export function ToggleGroup({ label, value, options, onChange, disabled, hideLabel }: {
  label: string; value: string; options: ToggleOption[]; onChange: (v: string) => void; disabled?: boolean; hideLabel?: boolean;
}) {
  const name = useId();
  return (
    <fieldset className="min-w-0" disabled={disabled}>
      <legend className={cx('mb-1 text-caption font-medium text-ink-muted', hideLabel && 'sr-only')}>{label}</legend>
      <div className="grid grid-cols-2 gap-1.5 sm:flex sm:flex-wrap">
        {options.map((o) => (
          <label key={o.value} className="relative min-w-0 cursor-pointer has-[:disabled]:cursor-not-allowed">
            <input type="radio" name={name} value={o.value} checked={value === o.value} onChange={() => onChange(o.value)} className="peer sr-only" />
            <span className={cx('flex min-h-11 items-center justify-center rounded-md border border-line-strong bg-surface px-3 text-center text-sm font-medium text-ink-muted',
              'transition-colors duration-fast peer-hover:bg-surface-2 peer-focus-visible:outline peer-focus-visible:outline-2 peer-focus-visible:outline-offset-2 peer-focus-visible:outline-focus',
              'peer-disabled:opacity-60', checkedTone[o.tone ?? 'neutral'])}>
              {o.label}
            </span>
          </label>
        ))}
      </div>
    </fieldset>
  );
}
