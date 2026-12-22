import { http } from '../http/client';

/** QR sign-in (ADR-128): wire types and calls. The computer side is anonymous; the phone side is a signed-in session. */
export type QrStatus = 'PENDING' | 'SCANNED' | 'APPROVED' | 'REJECTED' | 'EXPIRED' | 'CONSUMED' | 'CANCELLED';
export type QrStart = { code: string; pollSecret: string; matchNumber: number; expiresAt: string; expiresInSeconds: number };
export type QrLogin = { accessToken: string; expiresAt: string; mustChangePassword: boolean };
export type QrPoll = { status: QrStatus; login: QrLogin | null };
export type QrScan = { requestIp: string | null; device: string | null; createdAt: string; expiresAt: string; numberChoices: number[] };

export const qrApi = {
  start: (tenantCode?: string) =>
    http.raw<QrStart>('/auth/qr/start', { method: 'POST', body: { tenantCode: tenantCode || undefined }, anonymous: true }),
  poll: (pollSecret: string) => http.raw<QrPoll>('/auth/qr/poll', { method: 'POST', body: { pollSecret }, anonymous: true }),
  cancel: (pollSecret: string) => http.raw<{ status: QrStatus }>('/auth/qr/cancel', { method: 'POST', body: { pollSecret }, anonymous: true }),
  scan: (code: string) => http.raw<QrScan>('/auth/qr/scan', { method: 'POST', body: { code } }),
  approve: (code: string, matchNumber: number) => http.raw<{ approved: boolean }>('/auth/qr/approve', { method: 'POST', body: { code, matchNumber } }),
  reject: (code: string) => http.raw<{ rejected: boolean }>('/auth/qr/reject', { method: 'POST', body: { code } }),
};

/** Path of the phone's confirmation screen. */
export const QR_APPROVE_PATH = '/qr-login';

/**
 * The QR shown on the computer holds only `<origin>/qr-login#c=<one-time code>` – no token. The code sits in the URL fragment, so it is never
 * sent to a server in a request line, never written to a web-server log and never kept in a referrer.
 */
export const qrLoginLink = (origin: string, code: string) => `${origin}${QR_APPROVE_PATH}#c=${code}`;

/** Code from a fragment such as `#c=…` (or `c=…&x=…`), or null. */
export function codeFromHash(hash: string): string | null {
  const m = /(?:^|[#&])c=([A-Za-z0-9_-]{20,100})(?:&|$)/.exec(hash);
  return m ? m[1]! : null;
}

export type ParsedQr = { code: string } | { error: 'notLogin' } | { error: 'foreign'; host: string };

/**
 * Reads a scanned QR. Only a sign-in link of THIS site is accepted: a code from another address (a look-alike domain, a link someone sent)
 * is refused, so the phone never approves a request it cannot trust.
 */
export function parseQrLoginLink(text: string, origin: string): ParsedQr {
  let url: URL;
  try {
    url = new URL(text.trim());
  } catch {
    return { error: 'notLogin' };
  }
  if (url.pathname !== QR_APPROVE_PATH || !url.hash) return { error: 'notLogin' };
  if (url.origin !== origin) return { error: 'foreign', host: url.host };
  const code = codeFromHash(url.hash);
  return code ? { code } : { error: 'notLogin' };
}

/** The code waits here while the phone signs in first (the fragment does not survive the trip through the login page). Tab-scoped. */
const PENDING_KEY = 'landcore-qr-code';
export const pendingQrCode = {
  get: () => (typeof sessionStorage === 'undefined' ? null : sessionStorage.getItem(PENDING_KEY)),
  set: (code: string) => sessionStorage.setItem(PENDING_KEY, code),
  clear: () => typeof sessionStorage !== 'undefined' && sessionStorage.removeItem(PENDING_KEY),
};
