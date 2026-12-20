import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

type Listener = () => void;
function stubMatchMedia(dark: boolean) {
  const listeners = new Set<Listener>();
  const mq = {
    get matches() { return state.dark; },
    media: '(prefers-color-scheme: dark)',
    addEventListener: (_: string, l: Listener) => listeners.add(l),
    removeEventListener: (_: string, l: Listener) => listeners.delete(l),
  };
  const state = { dark };
  vi.stubGlobal('matchMedia', vi.fn(() => mq));
  window.matchMedia = globalThis.matchMedia;
  return { set(d: boolean) { state.dark = d; listeners.forEach((l) => l()); } };
}

async function load() {
  vi.resetModules();
  const m = await import('./theme');
  await m.useTheme.persist.rehydrate();
  return m;
}

describe('theme preference (ADR-108)', () => {
  beforeEach(() => localStorage.clear());
  afterEach(() => vi.unstubAllGlobals());

  it('defaults to system and follows the OS while in system mode', async () => {
    const os = stubMatchMedia(false);
    const { useTheme } = await load();
    expect(useTheme.getState().preference).toBe('system');
    expect(useTheme.getState().resolved).toBe('light');
    os.set(true);
    expect(useTheme.getState().resolved).toBe('dark');
    expect(useTheme.getState().mode).toBe('dark');
  });

  it('an explicit preference ignores OS changes and is persisted under the old key', async () => {
    const os = stubMatchMedia(false);
    const { useTheme, THEME_STORAGE_KEY } = await load();
    useTheme.getState().setPreference('dark');
    expect(useTheme.getState().resolved).toBe('dark');
    os.set(false);
    expect(useTheme.getState().resolved).toBe('dark');
    expect(THEME_STORAGE_KEY).toBe('landbase-theme');
    const saved = JSON.parse(localStorage.getItem('landbase-theme')!);
    expect(saved).toEqual({ state: { preference: 'dark' }, version: 1 });
  });

  it('toggle() switches to the opposite of what is on screen (backward compatible)', async () => {
    stubMatchMedia(true);
    const { useTheme } = await load();
    expect(useTheme.getState().mode).toBe('dark');
    useTheme.getState().toggle();
    expect(useTheme.getState().preference).toBe('light');
    expect(useTheme.getState().mode).toBe('light');
  });

  it('migrates the old { mode } value to an explicit preference', async () => {
    stubMatchMedia(false);
    localStorage.setItem('landbase-theme', JSON.stringify({ state: { mode: 'dark' }, version: 0 }));
    const { useTheme } = await load();
    expect(useTheme.getState().preference).toBe('dark');
    expect(useTheme.getState().resolved).toBe('dark');
  });

  it('migrateTheme handles junk', async () => {
    stubMatchMedia(false);
    const { migrateTheme } = await load();
    expect(migrateTheme({ mode: 'blue' }, 0)).toEqual({ preference: 'system' });
    expect(migrateTheme(null, 1)).toEqual({ preference: 'system' });
    expect(migrateTheme({ preference: 'light' }, 1)).toEqual({ preference: 'light' });
  });

  it('works without matchMedia (light)', async () => {
    vi.stubGlobal('matchMedia', undefined);
    const { useTheme, syncThemeClass } = await load();
    expect(useTheme.getState().resolved).toBe('light');
    syncThemeClass('dark');
    expect(document.documentElement.classList.contains('dark')).toBe(true);
    syncThemeClass('light');
    expect(document.documentElement.classList.contains('dark')).toBe(false);
  });
});
