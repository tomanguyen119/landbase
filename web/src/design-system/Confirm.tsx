import { createContext, useCallback, useContext, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Button } from './Button';
import { Dialog } from './Dialog';
import { Textarea } from './Field';

/**
 * Accessible replacement for window.confirm / window.prompt (ADR-111): same promise style, rendered as a design-system Dialog.
 * confirm() resolves true / false; prompt() resolves the trimmed text, or null when cancelled.
 * Without a provider (unit tests of a single page) it falls back to the browser dialogs, so no screen breaks.
 */
export type ConfirmOptions = {
  title: string;
  message?: ReactNode;
  confirmLabel?: string;
  cancelLabel?: string;
  tone?: 'default' | 'danger';
};
export type PromptOptions = ConfirmOptions & {
  label: string;
  defaultValue?: string;
  /** Default true: the confirm button stays disabled until something is typed. */
  required?: boolean;
  maxLength?: number;
  /** Minimum length of the trimmed text; the confirm button stays disabled and a hint says how many characters are needed. */
  minLength?: number;
};
type Api = { confirm: (o: ConfirmOptions) => Promise<boolean>; prompt: (o: PromptOptions) => Promise<string | null> };

const Ctx = createContext<Api | null>(null);

const fallback: Api = {
  confirm: async (o) => window.confirm(o.title),
  prompt: async (o) => {
    const v = window.prompt(o.label || o.title, o.defaultValue ?? '');
    if (v == null) return null;
    // The browser dialog cannot validate: text shorter than minLength counts as cancelled, never as a valid answer.
    return o.minLength && v.trim().length > 0 && v.trim().length < o.minLength ? null : v.trim();
  },
};

export function useConfirm(): Api {
  return useContext(Ctx) ?? fallback;
}

type Pending =
  | { kind: 'confirm'; opts: ConfirmOptions; resolve: (v: boolean) => void }
  | { kind: 'prompt'; opts: PromptOptions; resolve: (v: string | null) => void };

export function ConfirmProvider({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  const [pending, setPending] = useState<Pending | null>(null);
  const [text, setText] = useState('');
  const confirmRef = useRef<HTMLButtonElement>(null);
  const inputRef = useRef<HTMLTextAreaElement>(null);

  const confirm = useCallback((opts: ConfirmOptions) => new Promise<boolean>((resolve) => setPending({ kind: 'confirm', opts, resolve })), []);
  const prompt = useCallback((opts: PromptOptions) => new Promise<string | null>((resolve) => {
    setText(opts.defaultValue ?? '');
    setPending({ kind: 'prompt', opts, resolve });
  }), []);

  const close = (ok: boolean) => {
    if (!pending) return;
    if (pending.kind === 'confirm') pending.resolve(ok);
    else pending.resolve(ok ? text.trim() : null);
    setPending(null);
  };

  const p = pending;
  const required = p?.kind === 'prompt' && (p.opts.required ?? true);
  const minLength = p?.kind === 'prompt' ? p.opts.minLength ?? 0 : 0;
  const length = text.trim().length;
  const tooShort = minLength > 0 && length > 0 && length < minLength;
  const blocked = (required && length === 0) || tooShort;
  return (
    <Ctx.Provider value={{ confirm, prompt }}>
      {children}
      {p && (
        <Dialog open title={p.opts.title} onClose={() => close(false)} size="sm"
          initialFocus={p.kind === 'prompt' ? inputRef : confirmRef}
          footer={(
            <>
              <Button variant="secondary" onClick={() => close(false)}>{p.opts.cancelLabel ?? t('app.cancel')}</Button>
              <Button ref={confirmRef} variant={p.opts.tone === 'danger' ? 'danger' : 'primary'} disabled={blocked} onClick={() => close(true)}>
                {p.opts.confirmLabel ?? t('app.confirm')}
              </Button>
            </>
          )}>
          {p.opts.message && <div className="text-body text-ink-muted">{p.opts.message}</div>}
          {p.kind === 'prompt' && (
            <div className={p.opts.message ? 'mt-3' : ''}>
              <Textarea ref={inputRef} label={p.opts.label} required={required} rows={3} maxLength={p.opts.maxLength} minLength={p.opts.minLength}
                hint={minLength > 0 ? t('ds.prompt.minLength', { count: minLength }) : undefined}
                error={tooShort ? t('ds.prompt.tooShort', { count: minLength, length }) : undefined}
                value={text} onChange={(e) => setText(e.target.value)} />
            </div>
          )}
        </Dialog>
      )}
    </Ctx.Provider>
  );
}
