import { useEffect } from 'react';
import { create } from 'zustand';

/** The business record on screen (AI context protocol 09 §5). The server re-checks access; this only says what the user is looking at. */
export type AiEntityRef = { type: string; id: number; label?: string };

/**
 * A question asked from a contextual button (ADR-099): the preset text, the agent it is meant for and, for a row inside a page (an opportunity
 * on the customer page, a quotation on the transaction page…), the record it is about. The server still routes under the user's permissions.
 */
export type AiAsk = { question: string; agent?: string; entity?: AiEntityRef | null; nonce: number };

type AiContextState = {
  entity: AiEntityRef | null;
  set: (e: AiEntityRef | null) => void;
  open: boolean;
  setOpen: (open: boolean) => void;
  pending: AiAsk | null;
  ask: (question: string, agent?: string, entity?: AiEntityRef | null) => void;
  /** The panel takes the pending question once (returns null when there is none). */
  take: () => AiAsk | null;
};

let nonce = 0;

export const useAiContextStore = create<AiContextState>()((set, get) => ({
  entity: null,
  set: (entity) => set({ entity }),
  open: false,
  setOpen: (open) => set({ open }),
  pending: null,
  ask: (question, agent, entity) => set({ open: true, pending: { question, agent, entity, nonce: ++nonce } }),
  take: () => {
    const p = get().pending;
    if (p) set({ pending: null });
    return p;
  },
}));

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
