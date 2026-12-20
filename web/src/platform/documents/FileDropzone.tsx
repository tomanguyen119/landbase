import { Camera, FileUp, X } from 'lucide-react';
import { useId, useRef, useState, type DragEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, cx, focusRing } from '../../design-system';

/** Human-readable file size (same rule as the document library). */
export function formatFileSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
}

/**
 * File picker for the document store (ADR-111 wave 2): drag and drop, "Chọn tệp", and on touch devices "Chụp ảnh"
 * (`capture="environment"` – the browser opens the camera only if it supports it and the user allows it; no permission tricks).
 * Only picks a File: validation (types, size) stays on the server, exactly as before.
 */
export function FileDropzone({ label, file, onFile, required, hint, accept, camera = true, disabled }: {
  label: string;
  file: File | null;
  onFile: (file: File | null) => void;
  required?: boolean;
  hint?: string;
  /** Passed to the "Chọn tệp" input as is (default: any type – the server decides). */
  accept?: string;
  /** Offer the camera button on touch devices (default true). */
  camera?: boolean;
  disabled?: boolean;
}) {
  const { t } = useTranslation();
  const id = useId();
  const browseRef = useRef<HTMLInputElement>(null);
  const cameraRef = useRef<HTMLInputElement>(null);
  const [over, setOver] = useState(false);

  const pick = (list: FileList | null | undefined) => {
    const f = list?.[0];
    if (f) onFile(f);
  };
  const onDrop = (e: DragEvent<HTMLDivElement>) => {
    e.preventDefault();
    setOver(false);
    if (!disabled) pick(e.dataTransfer?.files);
  };

  return (
    <div className="flex min-w-0 flex-col gap-1">
      <span id={`${id}-label`} className="text-sm font-medium text-ink">
        {label}
        {required && <span className="ml-0.5 text-danger" aria-hidden>*</span>}
      </span>
      <div
        role="group"
        aria-labelledby={`${id}-label`}
        aria-describedby={hint ? `${id}-hint` : undefined}
        data-testid="file-dropzone"
        onDragOver={(e) => { e.preventDefault(); if (!disabled) setOver(true); }}
        onDragLeave={() => setOver(false)}
        onDrop={onDrop}
        className={cx(
          'flex flex-col items-center gap-2 rounded-lg border border-dashed px-4 py-5 text-center transition-colors duration-fast',
          over ? 'border-primary bg-primary-soft' : 'border-line-strong bg-surface-2/50',
          disabled && 'opacity-60',
        )}
      >
        {file ? (
          <div className="flex w-full min-w-0 items-center gap-2 rounded-md border border-line bg-surface px-3 py-2 text-left">
            <FileUp className="h-4 w-4 shrink-0 text-ink-muted" aria-hidden />
            <span className="min-w-0 flex-1 truncate text-sm text-ink" title={file.name}>{file.name}</span>
            <span className="num shrink-0 text-caption text-ink-muted">{formatFileSize(file.size)}</span>
            <button type="button" onClick={() => onFile(null)} disabled={disabled} aria-label={t('docLib.drop.remove', { name: file.name })}
              className={cx('shrink-0 rounded-sm p-1 text-ink-muted hover:bg-surface-2 hover:text-ink', focusRing)}>
              <X className="h-4 w-4" aria-hidden />
            </button>
          </div>
        ) : (
          <>
            <FileUp className="h-6 w-6 text-ink-subtle" aria-hidden />
            <p className="text-sm text-ink-muted">{t('docLib.drop.title')}</p>
          </>
        )}
        <div className="flex flex-wrap items-center justify-center gap-2">
          <Button type="button" size="sm" disabled={disabled} onClick={() => browseRef.current?.click()}>
            {file ? t('docLib.drop.replace') : t('docLib.drop.browse')}
          </Button>
          {camera && (
            // Shown on touch screens only (phones, tablets); desktop browsers ignore `capture` anyway.
            <Button type="button" size="sm" disabled={disabled} className="hidden [@media(pointer:coarse)]:inline-flex"
              icon={<Camera className="h-4 w-4" aria-hidden />} onClick={() => cameraRef.current?.click()}>
              {t('docLib.drop.camera')}
            </Button>
          )}
        </div>
        <input ref={browseRef} type="file" className="sr-only" tabIndex={-1} accept={accept} aria-label={label} required={required && !file}
          disabled={disabled} onChange={(e) => { pick(e.target.files); e.target.value = ''; }} />
        {camera && (
          <input ref={cameraRef} type="file" className="sr-only" tabIndex={-1} accept="image/*,application/pdf" capture="environment"
            aria-label={t('docLib.drop.camera')} disabled={disabled} onChange={(e) => { pick(e.target.files); e.target.value = ''; }} />
        )}
      </div>
      {hint && <span id={`${id}-hint`} className="text-caption text-ink-muted">{hint}</span>}
    </div>
  );
}
