import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { useAuthStore } from '../auth/authStore';
import { http } from './client';

/** Wave 3: identical concurrent GETs share one request; nothing else is shared or cached. */
const ok = (data: unknown) => new Response(JSON.stringify({ success: true, data }), { status: 200, headers: { 'Content-Type': 'application/json' } });
let fetchMock: ReturnType<typeof vi.fn>;

beforeEach(() => {
  fetchMock = vi.fn(async () => ok({ n: 1 }));
  vi.stubGlobal('fetch', fetchMock);
  useAuthStore.getState().setToken('token-a', false);
});
afterEach(() => {
  vi.unstubAllGlobals();
  useAuthStore.getState().clear();
});

describe('http GET de-duplication', () => {
  it('shares one request between identical GETs in flight and sends again once settled', async () => {
    const [a, b] = await Promise.all([http.get('/land/parcels', { q: 'x' }), http.get('/land/parcels', { q: 'x' })]);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(a).toEqual({ n: 1 });
    expect(b).toEqual({ n: 1 });
    await http.get('/land/parcels', { q: 'x' });
    expect(fetchMock).toHaveBeenCalledTimes(2); // not a cache
  });

  it('does not share different queries, different tokens, calls with a signal, or POSTs', async () => {
    await Promise.all([http.get('/land/parcels', { q: 'x' }), http.get('/land/parcels', { q: 'y' })]);
    expect(fetchMock).toHaveBeenCalledTimes(2);
    const first = http.get('/a');
    useAuthStore.getState().setToken('token-b', false);
    await Promise.all([first, http.get('/a')]);
    expect(fetchMock).toHaveBeenCalledTimes(4);
    const ctl = new AbortController();
    await Promise.all([http.get('/b', undefined, ctl.signal), http.get('/b', undefined, ctl.signal)]);
    expect(fetchMock).toHaveBeenCalledTimes(6);
    await Promise.all([http.post('/c', { v: 1 }), http.post('/c', { v: 1 })]);
    expect(fetchMock).toHaveBeenCalledTimes(8);
    const keys = fetchMock.mock.calls.slice(6).map((c) => (c[1] as RequestInit).headers as Record<string, string>).map((h) => h['Idempotency-Key']);
    expect(keys[0]).not.toBe(keys[1]);
  });

  it('a failed shared GET rejects every caller and is not kept', async () => {
    fetchMock.mockImplementationOnce(async () => new Response(JSON.stringify({ success: false, error: { code: 'X', message: 'x' } }), { status: 500 }));
    const results = await Promise.allSettled([http.get('/d'), http.get('/d')]);
    expect(results.map((r) => r.status)).toEqual(['rejected', 'rejected']);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    await expect(http.get('/d')).resolves.toEqual({ n: 1 });
  });
});
