import { create } from 'zustand';

export type Me = {
  userId: number;
  tenantId: number;
  userType: string;
  isTenantAdmin: boolean;
  workingLegalEntityIds: number[];
  permissions: string[];
  stepUpUntil: string | null;
};

/** The access token lives only in memory; the refresh token is an HttpOnly cookie the browser sends to /api/v1/auth (06 §3.1). */
type AuthState = {
  accessToken: string | null;
  mustChangePassword: boolean;
  me: Me | null;
  setToken: (token: string | null, mustChangePassword?: boolean) => void;
  setMe: (me: Me | null) => void;
  clear: () => void;
};

/**
 * A non-secret hint that this browser holds a refresh cookie (the cookie itself is HttpOnly and invisible to scripts). Without it a fresh
 * visitor goes straight to the login page instead of making a refresh call that can only fail.
 */
const HINT = 'landbase-session';
export const sessionHint = {
  has: () => typeof localStorage !== 'undefined' && localStorage.getItem(HINT) === '1',
  set: () => localStorage.setItem(HINT, '1'),
  clear: () => localStorage.removeItem(HINT),
};

export const useAuthStore = create<AuthState>((set) => ({
  accessToken: null,
  mustChangePassword: false,
  me: null,
  setToken: (accessToken, mustChangePassword = false) => {
    if (accessToken) sessionHint.set();
    set({ accessToken, mustChangePassword });
  },
  setMe: (me) => set({ me }),
  clear: () => {
    sessionHint.clear();
    set({ accessToken: null, me: null, mustChangePassword: false });
  },
}));
