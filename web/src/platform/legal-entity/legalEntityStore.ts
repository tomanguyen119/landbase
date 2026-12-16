import { create } from 'zustand';
import { persist } from 'zustand/middleware';

/** Working legal entity sent as X-Legal-Entity-Id (06 §1.5): a single id, or 'ALL' (group view permission). null = server default. */
type LegalEntityState = { current: string | null; setCurrent: (v: string | null) => void };

export const useLegalEntityStore = create<LegalEntityState>()(
  persist((set) => ({ current: null, setCurrent: (current) => set({ current }) }), { name: 'landbase-legal-entity' }),
);
