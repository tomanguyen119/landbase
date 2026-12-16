import { create } from 'zustand';
import { persist } from 'zustand/middleware';
import type { Mode } from '../design-system/tokens';

type ThemeState = { mode: Mode; toggle: () => void };
const initial: Mode = typeof window !== 'undefined' && window.matchMedia?.('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';

export const useTheme = create<ThemeState>()(
  persist((set, get) => ({ mode: initial, toggle: () => set({ mode: get().mode === 'dark' ? 'light' : 'dark' }) }), { name: 'landbase-theme' }),
);

export function syncThemeClass(mode: Mode) {
  document.documentElement.classList.toggle('dark', mode === 'dark');
}
