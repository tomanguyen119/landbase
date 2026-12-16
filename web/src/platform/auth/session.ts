import { http } from '../http/client';
import { useAuthStore, type Me } from './authStore';

type TokenResponse = { accessToken: string; expiresAt: string; mustChangePassword: boolean };

export async function login(tenantCode: string, userName: string, password: string) {
  const t = await http.raw<TokenResponse>('/auth/login', { method: 'POST', body: { tenantCode, userName, password }, anonymous: true });
  useAuthStore.getState().setToken(t.accessToken, t.mustChangePassword);
  if (!t.mustChangePassword) await loadMe();
  return t;
}

export async function loadMe() {
  const me = await http.get<Me>('/auth/me');
  useAuthStore.getState().setMe(me);
  return me;
}

export async function changePassword(currentPassword: string, newPassword: string) {
  const t = await http.post<TokenResponse>('/auth/change-password', { currentPassword, newPassword });
  useAuthStore.getState().setToken(t.accessToken, false);
  await loadMe();
}

export async function stepUp(password: string) {
  await http.post<{ until: string }>('/security/step-up', { password });
  await loadMe();
}

export async function logout() {
  try {
    await http.raw('/auth/logout', { method: 'POST', body: {}, anonymous: true });
  } finally {
    useAuthStore.getState().clear();
  }
}
