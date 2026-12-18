import { useEffect, useState } from 'react';
import { Navigate, Outlet, useLocation } from 'react-router';
import { Loading } from '../design-system';
import { sessionHint, useAuthStore } from '../platform/auth/authStore';
import { homeOf } from '../platform/auth/home';
import { loadMe } from '../platform/auth/session';
import { refreshAccessToken } from '../platform/http/client';

/**
 * Guard for /app (UX only – the server authenticates every request). On a fresh page load the in-memory token is gone, so it tries the
 * refresh cookie once; a user who must change the password is sent to /auth/change-password; only users of the shell's type enter it (others go to their own home).
 */
export function RequireAuth({ userType = 'INTERNAL' }: { userType?: 'INTERNAL' | 'CUSTOMER' | 'AGENCY' | 'VENDOR' }) {
  const token = useAuthStore((s) => s.accessToken);
  const me = useAuthStore((s) => s.me);
  const mustChange = useAuthStore((s) => s.mustChangePassword);
  const loc = useLocation();
  const [state, setState] = useState<'checking' | 'done'>(token && me ? 'done' : 'checking');

  useEffect(() => {
    if (state !== 'checking') return;
    let alive = true;
    (async () => {
      try {
        const ok = token ? true : sessionHint.has() ? await refreshAccessToken() : false;
        if (ok && !useAuthStore.getState().mustChangePassword) await loadMe();
      } catch {
        useAuthStore.getState().clear();
      } finally {
        if (alive) setState('done');
      }
    })();
    return () => {
      alive = false;
    };
  }, [state, token]);

  if (state === 'checking') return <Loading />;
  if (!useAuthStore.getState().accessToken) return <Navigate to={`/auth/login?next=${encodeURIComponent(loc.pathname)}`} replace />;
  if (mustChange) return <Navigate to="/auth/change-password" replace />;
  if (me && me.userType !== userType) return <Navigate to={homeOf(me.userType)} replace />;
  return <Outlet />;
}
