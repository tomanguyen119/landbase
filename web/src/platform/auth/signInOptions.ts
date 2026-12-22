import { useEffect, useState } from 'react';
import { http } from '../http/client';

/** GET /auth/options (ADR-128): whether this address needs a tenant code and, when it belongs to one tenant, that tenant's display name. */
export type SignInOptions = { tenantCodeRequired: boolean; tenantName: string | null; qrLoginEnabled: boolean };

/** Shown when the server cannot be asked (older API, network): the tenant field stays, exactly as before. */
export const FALLBACK_OPTIONS: SignInOptions = { tenantCodeRequired: true, tenantName: null, qrLoginEnabled: false };

let cached: Promise<SignInOptions> | null = null;

export function fetchSignInOptions(): Promise<SignInOptions> {
  cached ??= http.raw<SignInOptions>('/auth/options', { anonymous: true }).catch(() => {
    cached = null; // ask again next time
    return FALLBACK_OPTIONS;
  });
  return cached;
}

/** Test hook: forget the cached answer. */
export const resetSignInOptions = () => {
  cached = null;
};

/** The sign-in options, null while loading. Asked once per page load and shared by the sign-in screens. */
export function useSignInOptions(): SignInOptions | null {
  const [value, setValue] = useState<SignInOptions | null>(null);
  useEffect(() => {
    let alive = true;
    void fetchSignInOptions().then((o) => {
      if (alive) setValue(o);
    });
    return () => {
      alive = false;
    };
  }, []);
  return value;
}
