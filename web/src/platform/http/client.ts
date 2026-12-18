import { useAuthStore } from '../auth/authStore';
import { useLegalEntityStore } from '../legal-entity/legalEntityStore';
import { HttpError, type ApiEnvelope } from './errors';
import { newIdempotencyKey } from './idempotency';

export const API_BASE = '/api/v1';

type StepUpHandler = () => Promise<boolean>;
let stepUpHandler: StepUpHandler | null = null;
/** The shell registers a dialog that asks for the password again (POST /security/step-up) and resolves true when it succeeded. */
export const registerStepUpHandler = (h: StepUpHandler | null) => {
  stepUpHandler = h;
};

let refreshing: Promise<boolean> | null = null;

/** Single-flight refresh: concurrent 401s wait for one POST /auth/refresh. A Web Lock keeps several tabs from racing the rotation. */
export function refreshAccessToken(): Promise<boolean> {
  if (!refreshing) {
    const run = async () => {
      const res = await fetch(`${API_BASE}/auth/refresh`, { method: 'POST', credentials: 'same-origin', headers: { 'X-LandBase-Client': 'web' } });
      if (!res.ok) {
        useAuthStore.getState().clear();
        return false;
      }
      const body = (await res.json()) as ApiEnvelope<{ accessToken: string; mustChangePassword: boolean }>;
      useAuthStore.getState().setToken(body.data!.accessToken, body.data!.mustChangePassword);
      return true;
    };
    const locks = typeof navigator !== 'undefined' ? navigator.locks : undefined;
    const p: Promise<boolean> = locks ? locks.request('landbase-refresh', () => run()).then((v) => v) : run();
    refreshing = p.finally(() => {
      refreshing = null;
    });
    return refreshing;
  }
  return refreshing;
}

export type RequestOptions = {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE';
  body?: unknown;
  query?: Record<string, string | number | boolean | null | undefined | string[]>;
  idempotencyKey?: string;
  ifMatch?: string;
  signal?: AbortSignal;
  /** Skip legal-entity header (auth endpoints). */
  anonymous?: boolean;
};

function buildUrl(path: string, query?: RequestOptions['query']) {
  const qs = new URLSearchParams();
  for (const [k, v] of Object.entries(query ?? {})) {
    if (v === null || v === undefined || v === '') continue;
    qs.set(k, Array.isArray(v) ? v.join(',') : String(v));
  }
  const s = qs.toString();
  return `${API_BASE}${path}${s ? `?${s}` : ''}`;
}

async function send<T>(path: string, opts: RequestOptions, retried: { auth?: boolean; stepUp?: boolean } = {}): Promise<T> {
  const headers: Record<string, string> = { 'X-LandBase-Client': 'web', 'Accept-Language': 'vi' };
  const token = useAuthStore.getState().accessToken;
  if (token && !opts.anonymous) headers.Authorization = `Bearer ${token}`;
  const le = useLegalEntityStore.getState().current;
  if (le && !opts.anonymous) headers['X-Legal-Entity-Id'] = le;
  const isForm = opts.body instanceof FormData;
  // Multipart bodies set their own boundary header; everything else is JSON.
  if (opts.body !== undefined && !isForm) headers['Content-Type'] = 'application/json';
  if (opts.idempotencyKey) headers['Idempotency-Key'] = opts.idempotencyKey;
  if (opts.ifMatch) headers['If-Match'] = `"${opts.ifMatch}"`;

  const res = await fetch(buildUrl(path, opts.query), {
    method: opts.method ?? 'GET',
    headers,
    body: opts.body === undefined ? undefined : isForm ? (opts.body as FormData) : JSON.stringify(opts.body),
    credentials: 'same-origin',
    signal: opts.signal,
  });

  if (res.status === 401 && !opts.anonymous && !retried.auth) {
    if (await refreshAccessToken()) return send<T>(path, opts, { ...retried, auth: true });
  }

  const text = await res.text();
  const env = text ? (JSON.parse(text) as ApiEnvelope<T>) : null;
  if (!res.ok || !env?.success) {
    const err = env?.error;
    const e = new HttpError(res.status, err?.code ?? `HTTP_${res.status}`, err?.message ?? res.statusText, err?.details, env?.traceId);
    if (e.code === 'STEP_UP_REQUIRED' && !retried.stepUp && stepUpHandler && (await stepUpHandler())) {
      return send<T>(path, opts, { ...retried, stepUp: true });
    }
    // ADR-058: the user's role requires two-step sign-in and it is not on yet – send them to the security page of their shell.
    if (e.code === 'MFA_ENROLLMENT_REQUIRED' && typeof window !== 'undefined') {
      const target = securityPath(window.location.pathname);
      if (target) window.location.assign(target);
    }
    throw e;
  }
  return env.data as T;
}

export const http = {
  get: <T>(path: string, query?: RequestOptions['query'], signal?: AbortSignal) => send<T>(path, { query, signal }),
  // Every POST carries an Idempotency-Key (ADR-063): forms that can be re-sent pass their own (useIdempotentMutation); otherwise one per call,
  // kept across the token-refresh / step-up retries of that call.
  post: <T>(path: string, body?: unknown, o: Omit<RequestOptions, 'method' | 'body'> = {}) =>
    send<T>(path, { ...o, idempotencyKey: o.idempotencyKey ?? newIdempotencyKey(), method: 'POST', body: body ?? {} }),
  put: <T>(path: string, body?: unknown, o: Omit<RequestOptions, 'method' | 'body'> = {}) => send<T>(path, { ...o, method: 'PUT', body: body ?? {} }),
  /** multipart/form-data upload (doc storage). The FormData is re-sent as-is if a token refresh or step-up retries the call. */
  upload: <T>(path: string, form: FormData, o: Omit<RequestOptions, 'method' | 'body'> = {}) =>
    send<T>(path, { ...o, idempotencyKey: o.idempotencyKey ?? newIdempotencyKey(), method: 'POST', body: form }),
  del: <T>(path: string, o: Omit<RequestOptions, 'method'> = {}) => send<T>(path, { ...o, method: 'DELETE' }),
  raw: send,
};

/** Security page of the shell the user is in, or null when already there / outside a shell. */
export function securityPath(pathname: string): string | null {
  const shell = /^\/(app|portal|agency|vendor)(\/|$)/.exec(pathname)?.[1];
  if (!shell) return null;
  const target = `/${shell}/security`;
  return pathname === target ? null : target;
}
