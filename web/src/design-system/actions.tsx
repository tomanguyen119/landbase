import { Plus } from 'lucide-react';
import { useCallback, useState, type ReactNode } from 'react';
import { Button, Dialog } from './index';
import { OverflowMenu as BaseOverflowMenu, type MenuItem } from './OverflowMenu';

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

export type OverflowItem = MenuItem;

/** "…" menu with secondary and destructive actions, outlined to sit beside header buttons (the shared OverflowMenu, button variant). */
export function OverflowMenu(props: Omit<Parameters<typeof BaseOverflowMenu>[0], 'variant'>) {
  return <BaseOverflowMenu {...props} variant="button" />;
}
