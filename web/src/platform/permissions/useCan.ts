import { useAuthStore } from '../auth/authStore';

/** UX only: hides what the user cannot do. The server checks every request again (05). */
export function useCan(...perms: string[]): boolean {
  const me = useAuthStore((s) => s.me);
  if (!me) return false;
  if (perms.length === 0) return true;
  return perms.some((p) => me.permissions.includes(p));
}
