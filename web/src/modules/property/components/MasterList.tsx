import type { ReactNode } from 'react';
import { cx, focusRing } from '../../../design-system';

/**
 * Master list of a master–detail screen (price lists, sales policies, payment methods): a labelled list of buttons, the chosen one marked
 * with aria-current. Proposed for promotion to the design system (wave 2, a13).
 */
export function MasterList<T>({ items, label, selectedId, onSelect, itemKey, render }: {
  items: T[]; label: string; selectedId: number | null; onSelect: (item: T) => void; itemKey: (item: T) => number; render: (item: T) => ReactNode;
}) {
  return (
    <nav aria-label={label} className="rounded-lg border border-line bg-surface p-1.5 shadow-card">
      <ul className="flex max-h-[32rem] flex-col gap-0.5 overflow-y-auto scrollbar-thin">
        {items.map((it) => {
          const active = itemKey(it) === selectedId;
          return (
            <li key={itemKey(it)}>
              <button type="button" aria-current={active || undefined} onClick={() => onSelect(it)}
                className={cx('w-full rounded-md px-3 py-2 text-left text-sm transition-colors duration-fast ease-standard', focusRing,
                  active ? 'bg-primary-soft text-ink' : 'hover:bg-surface-2')}>
                {render(it)}
              </button>
            </li>
          );
        })}
      </ul>
    </nav>
  );
}
