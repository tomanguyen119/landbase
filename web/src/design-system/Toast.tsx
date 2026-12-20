import { CircleAlert, CircleCheck, Info, TriangleAlert, X } from 'lucide-react';
import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { cx, focusRing } from './utils';

export type ToastTone = 'info' | 'success' | 'warning' | 'danger';
export type ToastInput = { title: string; description?: string; tone?: ToastTone; /** ms; 0 keeps it until closed. Default 5000 (danger 8000). */ duration?: number;
  action?: { label: string; onClick: () => void } };
type ToastItem = ToastInput & { id: number };
type ToastApi = { show: (t: ToastInput) => number; dismiss: (id: number) => void };

const Ctx = createContext<ToastApi | null>(null);

/** Toasts from anywhere below the provider. Without a provider the calls are no-ops (never crash a screen for a notice). */
export function useToast(): ToastApi {
  return useContext(Ctx) ?? { show: () => -1, dismiss: () => {} };
}

const toneCls: Record<ToastTone, { icon: ReactNode; cls: string }> = {
  info: { icon: <Info className="h-4 w-4 text-info" aria-hidden />, cls: '' },
  success: { icon: <CircleCheck className="h-4 w-4 text-success" aria-hidden />, cls: '' },
  warning: { icon: <TriangleAlert className="h-4 w-4 text-warning" aria-hidden />, cls: '' },
  danger: { icon: <CircleAlert className="h-4 w-4 text-danger" aria-hidden />, cls: 'border-danger/40' },
};

function ToastView({ item, onClose }: { item: ToastItem; onClose: () => void }) {
  const { t } = useTranslation();
  const tone = item.tone ?? 'info';
  const duration = item.duration ?? (tone === 'danger' ? 8000 : 5000);
  const timer = useRef<ReturnType<typeof setTimeout>>();
  const close = useRef(onClose);
  close.current = onClose;
  const start = useCallback(() => {
    clearTimeout(timer.current);
    if (duration > 0) timer.current = setTimeout(() => close.current(), duration);
  }, [duration]);
  useEffect(() => { start(); return () => clearTimeout(timer.current); }, [start]);
  return (
    <li role={tone === 'danger' ? 'alert' : 'status'}
      onMouseEnter={() => clearTimeout(timer.current)} onMouseLeave={start} onFocus={() => clearTimeout(timer.current)}
      className={cx('pointer-events-auto flex w-full items-start gap-3 rounded-lg border border-line bg-surface-elevated p-3 text-sm shadow-overlay motion-safe:animate-toast-in sm:w-96', toneCls[tone].cls)}>
      <span className="mt-0.5">{toneCls[tone].icon}</span>
      <div className="min-w-0 flex-1">
        <p className="font-medium text-ink">{item.title}</p>
        {item.description && <p className="mt-0.5 text-caption text-ink-muted">{item.description}</p>}
        {item.action && (
          <button type="button" onClick={() => { item.action!.onClick(); onClose(); }}
            className={cx('mt-1.5 rounded-sm text-caption font-semibold text-primary hover:underline', focusRing)}>{item.action.label}</button>
        )}
      </div>
      <button type="button" aria-label={t('ds.toast.dismiss')} onClick={onClose} className={cx('rounded-sm p-0.5 text-ink-subtle hover:bg-surface-2 hover:text-ink', focusRing)}>
        <X className="h-3.5 w-3.5" aria-hidden />
      </button>
    </li>
  );
}

/** Toast provider: a live region (bottom-right, bottom on phones). Errors are announced assertively (role="alert"), others politely. */
export function ToastProvider({ children, max = 4 }: { children: ReactNode; max?: number }) {
  const { t } = useTranslation();
  const [items, setItems] = useState<ToastItem[]>([]);
  const seq = useRef(0);
  const dismiss = useCallback((id: number) => setItems((xs) => xs.filter((x) => x.id !== id)), []);
  const show = useCallback((input: ToastInput) => {
    const id = ++seq.current;
    setItems((xs) => [...xs, { ...input, id }].slice(-max));
    return id;
  }, [max]);
  const api = useMemo(() => ({ show, dismiss }), [show, dismiss]);
  return (
    <Ctx.Provider value={api}>
      {children}
      <section aria-label={t('ds.toast.region')} aria-live="polite"
        className="pointer-events-none fixed inset-x-0 bottom-0 z-toast flex justify-center p-4 pb-[max(1rem,env(safe-area-inset-bottom))] sm:inset-x-auto sm:right-0 sm:justify-end">
        <ol className="flex w-full flex-col gap-2 sm:w-auto">
          {items.map((it) => <ToastView key={it.id} item={it} onClose={() => dismiss(it.id)} />)}
        </ol>
      </section>
    </Ctx.Provider>
  );
}
