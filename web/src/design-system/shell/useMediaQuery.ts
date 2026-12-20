import { useEffect, useState } from 'react';

/** Breakpoints of the application shell (ADR-109): phone < 640 px (bottom tab bar), tablet < 1024 px (icon rail by default). */
export const PHONE_QUERY = '(max-width: 639.98px)';
export const TABLET_QUERY = '(max-width: 1023.98px)';

const matches = (query: string) => typeof window !== 'undefined' && typeof window.matchMedia === 'function' && window.matchMedia(query).matches;

/** True while the media query matches; false where matchMedia does not exist (tests, old browsers) – the desktop layout. */
export function useMediaQuery(query: string): boolean {
  const [value, setValue] = useState(() => matches(query));
  useEffect(() => {
    if (typeof window === 'undefined' || typeof window.matchMedia !== 'function') return;
    const mql = window.matchMedia(query);
    const on = () => setValue(mql.matches);
    on();
    mql.addEventListener?.('change', on);
    return () => mql.removeEventListener?.('change', on);
  }, [query]);
  return value;
}

/** The query of the initial state only (no subscription) – e.g. the default of a persisted preference. */
export const mediaMatches = matches;
