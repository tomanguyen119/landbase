import { MoreHorizontal, Plus } from 'lucide-react';
import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, cx } from './index';

/** "+ Thêm …" as a quiet button (card header / section) that opens the add form in a dialog, so a read view stays a read view. */
export function AddInDialog({ label, children, wide }: { label: string; children: (done: () => void) => ReactNode; wide?: boolean }) {
  const [open, setOpen] = useState(false);
  const close = useCallback(() => setOpen(false), []);
  return (
    <>
      <Button variant="ghost" className="!min-h-8 !px-2.5 text-sm" onClick={() => setOpen(true)}>
        <Plus className="h-4 w-4" aria-hidden />
        {label}
      </Button>
      <Dialog open={open} title={label} onClose={close} size={wide ? 'wide' : 'md'}>{open && children(close)}</Dialog>
    </>
  );
}

export type OverflowItem = { key: string; label: ReactNode; onSelect: () => void; danger?: boolean; icon?: ReactNode };

/** "…" button with secondary and destructive actions: keeps a header to one primary + one secondary button. */
export function OverflowMenu({ items, label }: { items: OverflowItem[]; label?: string }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    const onDown = (e: MouseEvent) => { if (!ref.current?.contains(e.target as Node)) setOpen(false); };
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') setOpen(false); };
    document.addEventListener('mousedown', onDown);
    window.addEventListener('keydown', onKey);
    return () => { document.removeEventListener('mousedown', onDown); window.removeEventListener('keydown', onKey); };
  }, [open]);
  if (items.length === 0) return null;
  return (
    <div ref={ref} className="relative">
      <Button aria-label={label ?? t('app.moreActions')} title={label ?? t('app.moreActions')} aria-haspopup="menu" aria-expanded={open}
        className="!px-2" onClick={() => setOpen((v) => !v)}>
        <MoreHorizontal className="h-4 w-4" aria-hidden />
      </Button>
      {open && (
        <div role="menu" className="absolute right-0 top-full z-30 mt-1.5 min-w-52 rounded-xl border border-line bg-surface p-1 shadow-xl shadow-navy/10">
          {items.map((it) => (
            <button key={it.key} role="menuitem" type="button" onClick={() => { setOpen(false); it.onSelect(); }}
              className={cx('flex w-full items-center gap-2.5 rounded-lg px-3 py-2 text-left text-sm transition-colors hover:bg-surface-2',
                it.danger ? 'text-danger-fg' : 'text-ink')}>
              {it.icon}
              {it.label}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}
