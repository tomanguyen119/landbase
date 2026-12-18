import { useEffect } from 'react';
import { create } from 'zustand';

/** The business record on screen (AI context protocol 09 §5). The server re-checks access; this only says what the user is looking at. */
export type AiEntityRef = { type: string; id: number; label?: string };
type AiContextState = { entity: AiEntityRef | null; set: (e: AiEntityRef | null) => void };

export const useAiContextStore = create<AiContextState>()((set) => ({ entity: null, set: (entity) => set({ entity }) }));

/** Declares the record a page shows while it is mounted. */
export function useAiContext(entity: AiEntityRef | null) {
  const set = useAiContextStore((s) => s.set);
  const key = entity ? `${entity.type}:${entity.id}:${entity.label ?? ''}` : '';
  useEffect(() => {
    set(entity);
    return () => set(null);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, set]);
}
