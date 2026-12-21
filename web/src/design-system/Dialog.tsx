import { X } from 'lucide-react';
import { useId, useRef, type ReactNode, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';
import { useFocusTrap } from './useFocusTrap';
import { cx, focusRing } from './utils';

/** The one modal backdrop of the app: clearly dimmed in light and dark themes, scrolls when the dialog is taller than the screen. */
export const dialogOverlayCls =
  'fixed inset-0 z-50 flex justify-center overflow-y-auto bg-overlay/45 p-4 backdrop-blur-[2px] motion-safe:animate-fade-in dark:bg-overlay/70';

const widths = { sm: 'max-w-sm', md: 'max-w-md', lg: 'max-w-2xl', wide: 'max-w-4xl' } as const;

function CloseButton({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  return (
    <button type="button" aria-label={t('app.close')} onClick={onClose}
      className={cx('rounded-sm p-1 text-ink-muted transition-colors duration-fast hover:bg-surface-2 hover:text-ink', focusRing)}>
      <X className="h-4 w-4" aria-hidden />
    </button>
  );
}

/**
 * Modal dialog: focus moves inside on open (first field, else the first control), Tab stays inside, Esc closes, focus returns to the opener.
 * size "wide" for dialogs that hold a table (statement detail); the default suits forms.
 */
export function Dialog({ open, title, onClose, children, size = 'md', description, footer, initialFocus }: {
  open: boolean; title: string; onClose: () => void; children: ReactNode;
  size?: 'sm' | 'md' | 'lg' | 'wide';
  description?: ReactNode;
  /** Action row (Hủy / Lưu), right-aligned. */
  footer?: ReactNode;
  initialFocus?: RefObject<HTMLElement>;
}) {
  const ref = useRef<HTMLDivElement>(null);
  const descId = useId();
  useFocusTrap(ref, open, onClose, initialFocus);
  if (!open) return null;
  return (
    <div className={cx(dialogOverlayCls, 'items-start')}>
      <div ref={ref} role="dialog" aria-modal="true" aria-label={title} aria-describedby={description ? descId : undefined}
        className={cx('my-auto w-full rounded-lg border border-line bg-surface-elevated shadow-overlay motion-safe:animate-scale-in', widths[size])}>
        <header className="flex items-start justify-between gap-3 border-b border-line px-5 py-3">
          <div className="min-w-0">
            <h2 className="text-headline tracking-tight text-ink">{title}</h2>
            {description && <p id={descId} className="mt-0.5 text-caption text-ink-muted">{description}</p>}
          </div>
          <CloseButton onClose={onClose} />
        </header>
        <div className="p-5">{children}</div>
        {footer && <footer className="flex flex-wrap items-center justify-end gap-2 border-t border-line px-5 py-3">{footer}</footer>}
      </div>
    </div>
  );
}

export type DrawerSide = 'right' | 'left' | 'bottom';
export type DrawerProps = {
  open: boolean; title: string; onClose: () => void; children: ReactNode;
  side?: DrawerSide;
  description?: ReactNode;
  footer?: ReactNode;
  /** Width of a side drawer: md 420px (AI panel / record detail), lg 640px. */
  size?: 'md' | 'lg';
  /** Keep the page usable behind (no scrim, no focus trap) – e.g. a floating map inspector. Default modal. */
  modal?: boolean;
  initialFocus?: RefObject<HTMLElement>;
};

/**
 * Drawer (side) / Sheet (bottom). Use a Drawer for detail or secondary work beside the current list or map (the context stays visible);
 * a Sheet on phones for actions and filters; a Dialog for short, blocking decisions and forms.
 */
export function Drawer({ open, title, onClose, children, side = 'right', description, footer, size = 'md', modal = true, initialFocus }: DrawerProps) {
  const ref = useRef<HTMLDivElement>(null);
  const descId = useId();
  useFocusTrap(ref, open, onClose, initialFocus, modal);
  if (!open) return null;
  const panel = cx(
    'fixed z-50 flex flex-col border-line bg-surface-elevated shadow-overlay',
    side === 'right' && 'inset-y-0 right-0 w-full border-l motion-safe:animate-slide-in-right',
    side === 'left' && 'inset-y-0 left-0 w-full border-r motion-safe:animate-slide-in-left',
    side === 'bottom' && 'inset-x-0 bottom-0 max-h-[85vh] rounded-t-xl border-t pb-[env(safe-area-inset-bottom)] motion-safe:animate-slide-in-bottom',
    side !== 'bottom' && (size === 'lg' ? 'sm:max-w-[640px]' : 'sm:max-w-[420px]'),
  );
  return (
    <>
      {modal && <div className="fixed inset-0 z-50 bg-overlay/35 motion-safe:animate-fade-in dark:bg-overlay/60" aria-hidden onClick={onClose} />}
      <div ref={ref} role="dialog" aria-modal={modal || undefined} aria-label={title} aria-describedby={description ? descId : undefined} className={panel}>
        {side === 'bottom' && <div aria-hidden className="mx-auto mt-2 h-1 w-10 rounded-full bg-line-strong" />}
        <header className="flex items-start justify-between gap-3 border-b border-line px-5 py-3">
          <div className="min-w-0">
            <h2 className="text-headline tracking-tight text-ink">{title}</h2>
            {description && <p id={descId} className="mt-0.5 text-caption text-ink-muted">{description}</p>}
          </div>
          <CloseButton onClose={onClose} />
        </header>
        <div className="min-h-0 flex-1 overflow-y-auto p-4">{children}</div>
        {footer && <footer className="flex flex-wrap items-center justify-end gap-2 border-t border-line px-4 py-3">{footer}</footer>}
      </div>
    </>
  );
}

/** Bottom sheet – a Drawer from the bottom edge (phones: filters, quick actions). */
export function Sheet(props: Omit<DrawerProps, 'side' | 'size'>) {
  return <Drawer {...props} side="bottom" />;
}
