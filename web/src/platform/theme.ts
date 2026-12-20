import { create } from 'zustand';
import { persist } from 'zustand/middleware';
import type { Mode } from '../design-system/tokens';

/**
 * Theme (ADR-108): the user picks light, dark or "follow the system"; `resolved` is what is on screen. `mode` (= resolved) and `toggle()` stay for
 * the code written before the preference existed. Persisted under the same key as before ("landbase-theme"); the old `{ mode }` value is migrated
 * to an explicit preference so nobody's screen changes on upgrade.
 */
export type ThemePreference = Mode | 'system';
export type ThemeState = {
  preference: ThemePreference;
  resolved: Mode;
  /** Same as `resolved` – kept for backward compatibility. */
  mode: Mode;
  setPreference: (p: ThemePreference) => void;
  /** Switches to the opposite of what is on screen (an explicit light / dark preference). */
  toggle: () => void;
};

export const THEME_STORAGE_KEY = 'landbase-theme';
const DARK_QUERY = '(prefers-color-scheme: dark)';

const systemQuery = (): MediaQueryList | undefined =>
  typeof window !== 'undefined' && typeof window.matchMedia === 'function' ? window.matchMedia(DARK_QUERY) : undefined;

export const systemMode = (): Mode => (systemQuery()?.matches ? 'dark' : 'light');
export const resolveTheme = (p: ThemePreference): Mode => (p === 'system' ? systemMode() : p);
const isPreference = (v: unknown): v is ThemePreference => v === 'light' || v === 'dark' || v === 'system';

/** Persisted shape v0 was `{ mode: 'light' | 'dark' }`; v1 is `{ preference }`. */
export function migrateTheme(persisted: unknown, version: number): { preference: ThemePreference } {
  const s = (persisted ?? {}) as { mode?: unknown; preference?: unknown };
  if (version < 1) return { preference: isPreference(s.mode) && s.mode !== 'system' ? s.mode : 'system' };
  return { preference: isPreference(s.preference) ? s.preference : 'system' };
}

export const useTheme = create<ThemeState>()(
  persist(
    (set, get) => {
      const initial = resolveTheme('system');
      return {
        preference: 'system',
        resolved: initial,
        mode: initial,
        setPreference: (preference) => {
          const resolved = resolveTheme(preference);
          set({ preference, resolved, mode: resolved });
        },
        toggle: () => get().setPreference(get().resolved === 'dark' ? 'light' : 'dark'),
      };
    },
    {
      name: THEME_STORAGE_KEY,
      version: 1,
      partialize: (s) => ({ preference: s.preference }),
      migrate: (persisted, version) => migrateTheme(persisted, version) as unknown as ThemeState,
      merge: (persisted, current) => {
        const preference = migrateTheme(persisted, 1).preference;
        const resolved = resolveTheme(preference);
        return { ...current, preference, resolved, mode: resolved };
      },
    },
  ),
);

/** Follows the operating system while the preference is "system". Returns the unsubscribe function. */
export function watchSystemTheme(): () => void {
  const mq = systemQuery();
  if (!mq) return () => {};
  const onChange = () => {
    const s = useTheme.getState();
    if (s.preference !== 'system') return;
    const resolved = systemMode();
    if (resolved !== s.resolved) useTheme.setState({ resolved, mode: resolved });
  };
  if (typeof mq.addEventListener === 'function') {
    mq.addEventListener('change', onChange);
    return () => mq.removeEventListener('change', onChange);
  }
  mq.addListener?.(onChange);
  return () => mq.removeListener?.(onChange);
}

watchSystemTheme();

export function syncThemeClass(mode: Mode) {
  document.documentElement.classList.toggle('dark', mode === 'dark');
}
