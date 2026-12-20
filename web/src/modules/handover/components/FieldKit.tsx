import { Camera, Paperclip, X } from 'lucide-react';
import { useId, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { cx, focusRing } from '../../../design-system';

/**
 * Field kit for handover staff on site (wave 2, mobile). Local to the handover module; proposed for promotion to the design system:
 * ActionBar (sticky bottom actions on phones), PhotoPicker (camera capture + file choice), ToggleGroup (large radio toggles).
 */

/**
 * The actions of the screen. Phones: a bar stuck to the bottom of the screen, above the shell's tab bar, with 44 px buttons that scroll
 * sideways when there are many. Tablet / desktop: an ordinary wrapping row (the page passes it to PageHeader there).
 */
export function ActionBar({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div role="toolbar" aria-label={label} data-testid="hdo-action-bar"
      className={cx('sticky bottom-[calc(3.5rem+env(safe-area-inset-bottom))] z-20 -mx-4 mt-4 border-t border-line bg-surface/90 px-4 py-2 backdrop-blur-xl',
        'supports-[backdrop-filter]:bg-surface/75 [&_button]:min-h-11 [&_button]:shrink-0')}>
      <div className="flex gap-2 overflow-x-auto scrollbar-thin">{children}</div>
    </div>
  );
}

const pickBtn = cx('inline-flex min-h-11 cursor-pointer items-center gap-2 rounded-md border border-line-strong bg-surface px-3 text-sm font-medium text-ink shadow-card',
  'hover:bg-surface-2 focus-within:outline focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-focus');

/**
 * Photos for an upload the screen already makes: "Chụp ảnh" opens the rear camera on phones (input capture="environment"; on a desktop it
 * opens the file chooser), "Chọn tệp" picks existing files with the screen's own accept list. Each pick adds to the list; files can be removed
 * before sending. The screen uploads `files` exactly as before.
 */
export function PhotoPicker({ label, files, onChange, accept, hint, compact }: {
  label: string; files: File[]; onChange: (files: File[]) => void; accept: string; hint?: ReactNode; compact?: boolean;
}) {
  const { t } = useTranslation();
  const id = useId();
  const add = (list: FileList | null) => {
    const picked = Array.from(list ?? []);
    if (picked.length > 0) onChange([...files, ...picked]);
  };
  return (
    <div role="group" aria-labelledby={`${id}-label`} className="flex min-w-0 flex-col gap-1.5">
      <span id={`${id}-label`} className={cx('font-medium text-ink', compact ? 'text-caption' : 'text-sm')}>{label}</span>
      <div className="flex flex-wrap gap-2">
        <label className={pickBtn}>
          <Camera className="h-4 w-4 text-ink-muted" aria-hidden />{t('hdo.mobile.takePhoto')}
          <input type="file" accept="image/*" capture="environment" className="sr-only" aria-label={`${label} – ${t('hdo.mobile.takePhoto')}`}
            onChange={(e) => { add(e.target.files); e.target.value = ''; }} />
        </label>
        <label className={pickBtn}>
          <Paperclip className="h-4 w-4 text-ink-muted" aria-hidden />{t('hdo.mobile.chooseFiles')}
          <input type="file" multiple accept={accept} className="sr-only" aria-label={`${label} – ${t('hdo.mobile.chooseFiles')}`}
            onChange={(e) => { add(e.target.files); e.target.value = ''; }} />
        </label>
      </div>
      {hint && <span className="text-caption text-ink-muted">{hint}</span>}
      {files.length > 0 && (
        <ul className="flex flex-col gap-1" aria-label={t('hdo.mobile.chosen', { n: files.length })}>
          {files.map((f, i) => (
            <li key={`${f.name}-${i}`} className="flex min-w-0 items-center gap-2 rounded-md bg-surface-2 py-1 pl-2 pr-1 text-caption">
              <span className="min-w-0 flex-1 truncate">{f.name}</span>
              <button type="button" aria-label={t('hdo.mobile.removeFile', { name: f.name })} onClick={() => onChange(files.filter((_, j) => j !== i))}
                className={cx('inline-flex h-9 w-9 shrink-0 items-center justify-center rounded-md text-ink-muted hover:bg-surface hover:text-ink', focusRing)}>
                <X className="h-4 w-4" aria-hidden />
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

export type ToggleOption = { value: string; label: string; tone?: 'success' | 'danger' | 'neutral' };
const checkedTone = {
  success: 'peer-checked:border-success peer-checked:bg-success-soft peer-checked:text-success-fg',
  danger: 'peer-checked:border-danger peer-checked:bg-danger-soft peer-checked:text-danger-fg',
  neutral: 'peer-checked:border-primary peer-checked:bg-primary-soft peer-checked:text-primary-dark dark:peer-checked:text-ink',
};

/**
 * Large toggles for one choice (native radio buttons: arrow keys, screen readers and 44 px touch targets for free). The colour follows the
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
