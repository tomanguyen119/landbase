import { Camera, Paperclip, X } from 'lucide-react';
import { useId, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { cx, focusRing } from './utils';

const pickBtn = cx('inline-flex min-h-11 cursor-pointer items-center gap-2 rounded-md border border-line-strong bg-surface px-3 text-sm font-medium text-ink shadow-card',
  'hover:bg-surface-2 focus-within:outline focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-focus');

/**
 * Photos for an upload the screen already makes (promoted from modules/handover in wave 3, a01-consolidation): "Chụp ảnh" opens the rear camera on phones (input capture="environment"; on a desktop it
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
          <Camera className="h-4 w-4 text-ink-muted" aria-hidden />{t('ds.photo.takePhoto')}
          <input type="file" accept="image/*" capture="environment" className="sr-only" aria-label={`${label} – ${t('ds.photo.takePhoto')}`}
            onChange={(e) => { add(e.target.files); e.target.value = ''; }} />
        </label>
        <label className={pickBtn}>
          <Paperclip className="h-4 w-4 text-ink-muted" aria-hidden />{t('ds.photo.chooseFiles')}
          <input type="file" multiple accept={accept} className="sr-only" aria-label={`${label} – ${t('ds.photo.chooseFiles')}`}
            onChange={(e) => { add(e.target.files); e.target.value = ''; }} />
        </label>
      </div>
      {hint && <span className="text-caption text-ink-muted">{hint}</span>}
      {files.length > 0 && (
        <ul className="flex flex-col gap-1" aria-label={t('ds.photo.chosen', { n: files.length })}>
          {files.map((f, i) => (
            <li key={`${f.name}-${i}`} className="flex min-w-0 items-center gap-2 rounded-md bg-surface-2 py-1 pl-2 pr-1 text-caption">
              <span className="min-w-0 flex-1 truncate">{f.name}</span>
              <button type="button" aria-label={t('ds.photo.removeFile', { name: f.name })} onClick={() => onChange(files.filter((_, j) => j !== i))}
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

