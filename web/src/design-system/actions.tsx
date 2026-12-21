import { Plus } from 'lucide-react';
import { useCallback, useState, type ReactNode } from 'react';
import { Button, Dialog } from './index';
import { OverflowMenu as BaseOverflowMenu, type MenuItem } from './OverflowMenu';

/**
 * Touch target of the compact header button: it keeps its 32px look on every screen, and on touch screens an invisible ::after grows the hit
 * area to 44px (32 + 2 × 6px) – the same technique as the chart card icon buttons – instead of overriding the Button's coarse-pointer min-height.
 */
export const addInDialogTriggerCls =
  'relative h-8 !min-h-0 !px-2.5 ' +
  "[@media(pointer:coarse)]:after:absolute [@media(pointer:coarse)]:after:inset-x-0 [@media(pointer:coarse)]:after:-inset-y-1.5 [@media(pointer:coarse)]:after:content-['']";

/** "+ Thêm …" as a quiet button (card header / section) that opens the add form in a dialog, so a read view stays a read view. */
export function AddInDialog({ label, children, wide }: { label: string; children: (done: () => void) => ReactNode; wide?: boolean }) {
  const [open, setOpen] = useState(false);
  const close = useCallback(() => setOpen(false), []);
  return (
    <>
      <Button variant="ghost" className={addInDialogTriggerCls} onClick={() => setOpen(true)}>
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
