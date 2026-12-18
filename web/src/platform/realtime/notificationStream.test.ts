import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { backoffDelay, createNotificationStream, parseSse, type NotificationStreamOptions, type StreamStatus } from './notificationStream';

/** A response body the test pushes chunks into and closes. */
function controllableBody() {
  const queue: Array<{ value?: Uint8Array; done: boolean }> = [];
  let waiting: ((r: { value?: Uint8Array; done: boolean }) => void) | null = null;
  let failWaiting: ((e: unknown) => void) | null = null;
  const enc = new TextEncoder();
  const deliver = (r: { value?: Uint8Array; done: boolean }) => {
    if (waiting) {
      const w = waiting;
      waiting = null;
      failWaiting = null;
      w(r);
    } else queue.push(r);
  };
  return {
    body: {
      getReader: () => ({
        read: () =>
          queue.length > 0
            ? Promise.resolve(queue.shift()!)
            : new Promise<{ value?: Uint8Array; done: boolean }>((res, rej) => {
                waiting = res;
                failWaiting = rej;
              }),
      }),
    } as unknown as Response['body'],
    push: (text: string) => deliver({ value: enc.encode(text), done: false }),
    close: () => deliver({ done: true }),
    abort: () => failWaiting?.(new DOMException('aborted', 'AbortError')),
  };
}

type Call = { url: string; init: RequestInit };

function setup(overrides: Partial<NotificationStreamOptions> = {}) {
  const calls: Call[] = [];
  const statuses: StreamStatus[] = [];
  const events: number[] = [];
  const responses: Array<() => Promise<Pick<Response, 'ok' | 'status' | 'body'>>> = [];
  let token: string | null = 't1';
  let clock = 0;
  const onResync = vi.fn();
  const refresh = vi.fn(async () => {
    token = 't2';
    return true;
  });
  const stream = createNotificationStream({
    url: '/api/v1/me/notifications/stream',
    getToken: () => token,
    refresh,
    onEvent: (e) => events.push(e.id),
    onStatus: (s) => statuses.push(s),
    onResync,
    random: () => 0, // lower bound of the jitter: delays are exactly half the exponential step
    now: () => clock,
    fetch: (url, init) => {
      calls.push({ url, init });
      const next = responses.shift();
      if (!next) return new Promise(() => {}); // never answers
      return next();
    },
    ...overrides,
  });
  return {
    stream,
    calls,
    statuses,
    events,
    refresh,
    onResync,
    setToken: (t: string | null) => (token = t),
    advanceClock: (ms: number) => (clock += ms),
    respond: (status: number, body: ReturnType<typeof controllableBody> | null = null) =>
      responses.push(() => Promise.resolve({ ok: status >= 200 && status < 300, status, body: body?.body ?? null })),
    networkError: () => responses.push(() => Promise.reject(new TypeError('Failed to fetch'))),
  };
}

const flush = async () => {
  for (let i = 0; i < 10; i++) await Promise.resolve();
};

describe('backoffDelay', () => {
  it('doubles per attempt with jitter between half and the full step, capped', () => {
    expect(backoffDelay(0, () => 0)).toBe(500);
    expect(backoffDelay(0, () => 1)).toBe(1000);
    expect(backoffDelay(1, () => 0)).toBe(1000);
    expect(backoffDelay(3, () => 1)).toBe(8000);
    expect(backoffDelay(10, () => 1)).toBe(30_000);
    expect(backoffDelay(50, () => 0, 1000, 60_000)).toBe(30_000);
    expect(backoffDelay(-1, () => 1)).toBe(1000);
  });
});

describe('parseSse', () => {
  it('returns complete messages, skips comments and keeps the unfinished tail', () => {
    const { messages, rest } = parseSse(': connected\n\nid: 7\nevent: notification\ndata: {"id":7}\n\n: ping\n\nevent: notif');
    expect(messages).toEqual([{ event: 'notification', data: '{"id":7}', id: '7' }]);
    expect(rest).toBe('event: notif');
    expect(parseSse('data: a\r\ndata: b\r\n\r\n').messages).toEqual([{ event: 'message', data: 'a\nb', id: undefined }]);
  });
});

describe('createNotificationStream', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('sends the token in the Authorization header, never in the URL, and delivers events split across chunks', async () => {
    const s = setup();
    const body = controllableBody();
    s.respond(200, body);
    s.stream.start();
    await flush();
    expect(s.calls).toHaveLength(1);
    expect(s.calls[0]!.url).toBe('/api/v1/me/notifications/stream');
    expect(s.calls[0]!.url).not.toContain('t1');
    expect((s.calls[0]!.init.headers as Record<string, string>).Authorization).toBe('Bearer t1');
    expect(s.statuses.at(-1)).toBe('live');
    body.push(': connected\n\nid: 5\nevent: notifi');
    body.push('cation\ndata: {"id":5,"title":"x","category":"WF","createdAt":"2026-12-18T00:00:00","unread":1}\n\n');
    await flush();
    expect(s.events).toEqual([5]);
    s.stream.stop();
  });

  it('reconnects with growing backoff and falls back to polling after repeated failures, then recovers', async () => {
    const s = setup();
    s.networkError();
    s.networkError();
    s.respond(500);
    s.stream.start();
    await flush();
    expect(s.calls).toHaveLength(1);
    expect(s.statuses).toEqual(['connecting']);

    await vi.advanceTimersByTimeAsync(499);
    expect(s.calls).toHaveLength(1); // first retry after 500 ms (attempt 0, jitter 0)
    await vi.advanceTimersByTimeAsync(1);
    expect(s.calls).toHaveLength(2);

    await vi.advanceTimersByTimeAsync(999);
    expect(s.calls).toHaveLength(2); // second retry after 1 s
    await vi.advanceTimersByTimeAsync(1);
    expect(s.calls).toHaveLength(3);
    await flush();
    expect(s.statuses.at(-1)).toBe('polling'); // third failure in a row: the bell polls every minute

    const body = controllableBody();
    s.respond(200, body);
    await vi.advanceTimersByTimeAsync(2000); // third retry after 2 s
    expect(s.calls).toHaveLength(4);
    await flush();
    expect(s.statuses.at(-1)).toBe('live');
    expect(s.onResync).not.toHaveBeenCalled(); // never live before: nothing missed
    s.stream.stop();
    expect(s.statuses.at(-1)).toBe('polling');
  });

  it('refreshes the token once on 401 and reconnects with the new token; gives up when the refresh fails', async () => {
    const s = setup();
    s.respond(401);
    s.respond(200, controllableBody());
    s.stream.start();
    await flush();
    expect(s.refresh).toHaveBeenCalledTimes(1);
    expect(s.calls).toHaveLength(2);
    expect((s.calls[1]!.init.headers as Record<string, string>).Authorization).toBe('Bearer t2');
    expect(s.statuses.at(-1)).toBe('live');
    s.stream.stop();

    const f = setup({ refresh: vi.fn(async () => false) });
    f.respond(401);
    f.stream.start();
    await flush();
    await vi.advanceTimersByTimeAsync(120_000);
    expect(f.calls).toHaveLength(1);
    expect(f.statuses.at(-1)).toBe('polling');
  });

  it('reconnects right away after a token refresh and resyncs what may have been missed', async () => {
    const s = setup();
    const first = controllableBody();
    s.respond(200, first);
    s.stream.start();
    await flush();
    expect(s.statuses.at(-1)).toBe('live');

    s.setToken('t9');
    s.respond(200, controllableBody());
    s.stream.restart();
    first.abort();
    await flush();
    expect(s.calls).toHaveLength(2);
    expect((s.calls[1]!.init.headers as Record<string, string>).Authorization).toBe('Bearer t9');
    expect(s.calls[0]!.init.signal?.aborted).toBe(true); // the old connection is closed
    expect(s.onResync).toHaveBeenCalledTimes(1);
    s.stream.stop();
  });

  it('reconnects soon after the server ends the stream (token expired / session check) and counts quick drops as failures', async () => {
    const s = setup();
    const body = controllableBody();
    s.respond(200, body);
    s.stream.start();
    await flush();
    body.push('event: end\ndata: {"reason":"TOKEN_EXPIRED"}\n\n');
    body.close();
    await flush();
    expect(s.statuses.at(-1)).toBe('connecting');
    const quick = controllableBody();
    s.respond(200, quick);
    await vi.advanceTimersByTimeAsync(500);
    expect(s.calls).toHaveLength(2);
    await flush();
    expect(s.onResync).toHaveBeenCalledTimes(1);

    // Closed after 1 s without an "end" event: a failure, retried with backoff rather than in a tight loop.
    s.advanceClock(1000);
    quick.close();
    await flush();
    await vi.advanceTimersByTimeAsync(499);
    expect(s.calls).toHaveLength(2);
    await vi.advanceTimersByTimeAsync(1);
    expect(s.calls).toHaveLength(3);
    s.stream.stop();
  });

  it('stops for good when the feature is off (503) and does nothing without a token', async () => {
    const s = setup();
    s.respond(503);
    s.stream.start();
    await flush();
    await vi.advanceTimersByTimeAsync(300_000);
    expect(s.calls).toHaveLength(1);
    expect(s.statuses.at(-1)).toBe('polling');

    const n = setup();
    n.setToken(null);
    n.stream.start();
    await flush();
    expect(n.calls).toHaveLength(0);
    expect(n.statuses).toEqual([]); // already 'polling': no change reported
  });
});
