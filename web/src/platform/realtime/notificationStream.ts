/**
 * Real-time notification stream (ADR-071): GET /api/v1/me/notifications/stream as Server-Sent Events, read with fetch() + ReadableStream
 * because EventSource cannot send the Authorization header (the token never goes in the query string).
 * Events are hints only ({id, title, category, createdAt, unread}); the bell refetches its list. While the stream is not live the bell polls
 * every minute, so the stream failing (or several API instances without a backplane) only makes the bell slower, never wrong.
 */

export type StreamStatus = 'connecting' | 'live' | 'polling';

export type NotificationStreamEvent = { id: number; title: string; category: string; createdAt: string; unread: number };

export type SseMessage = { event: string; data: string; id?: string };

/** Exponential backoff with "equal jitter": half fixed, half random, capped. attempt 0 ⇒ 0.5–1 s, 1 ⇒ 1–2 s … up to max/2–max. */
export function backoffDelay(attempt: number, random: () => number = Math.random, baseMs = 1_000, maxMs = 30_000): number {
  const exp = Math.min(maxMs, baseMs * 2 ** Math.min(Math.max(attempt, 0), 16));
  return Math.round(exp / 2 + random() * (exp / 2));
}

/** Splits buffered SSE text into complete messages (comments dropped); the unfinished tail is returned for the next chunk. */
export function parseSse(buffer: string): { messages: SseMessage[]; rest: string } {
  const normalized = buffer.replace(/\r\n?/g, '\n');
  const blocks = normalized.split('\n\n');
  const rest = blocks.pop() ?? '';
  const messages: SseMessage[] = [];
  for (const block of blocks) {
    let event = 'message';
    let id: string | undefined;
    const data: string[] = [];
    for (const line of block.split('\n')) {
      if (line === '' || line.startsWith(':')) continue;
      const i = line.indexOf(':');
      const field = i < 0 ? line : line.slice(0, i);
      const value = i < 0 ? '' : line.slice(i + 1).replace(/^ /, '');
      if (field === 'event') event = value;
      else if (field === 'data') data.push(value);
      else if (field === 'id') id = value;
    }
    if (data.length > 0) messages.push({ event, data: data.join('\n'), id });
  }
  return { messages, rest };
}

type FetchLike = (url: string, init: RequestInit) => Promise<Pick<Response, 'ok' | 'status' | 'body'>>;

export type NotificationStreamOptions = {
  url: string;
  getToken: () => string | null;
  /** Single-flight token refresh of the http client; resolves false when the session is over. */
  refresh: () => Promise<boolean>;
  onEvent: (e: NotificationStreamEvent) => void;
  onStatus: (s: StreamStatus) => void;
  /** Called when the stream is live again after a gap, so the client refetches what it may have missed. */
  onResync?: () => void;
  fetch?: FetchLike;
  random?: () => number;
  now?: () => number;
  /** Failed attempts in a row before the bell falls back to polling (reconnects keep going with backoff). */
  failuresBeforeFallback?: number;
  maxBackoffMs?: number;
};

export type NotificationStream = { start: () => void; stop: () => void; restart: () => void; readonly status: StreamStatus };

/** Statuses after which reconnecting is pointless until something changes (new token / page reload): feature off, route missing, forbidden. */
const PERMANENT = new Set([403, 404, 501, 503]);
/** A stream that closes sooner than this after opening counts as a failure (no hot reconnect loop). */
const MIN_HEALTHY_MS = 5_000;

export function createNotificationStream(o: NotificationStreamOptions): NotificationStream {
  const doFetch: FetchLike = o.fetch ?? ((url, init) => fetch(url, init));
  const now = o.now ?? (() => Date.now());
  const fallbackAfter = o.failuresBeforeFallback ?? 3;
  let status: StreamStatus = 'polling';
  let generation = 0;
  let running = false;
  let failures = 0;
  let everLive = false;
  let gap = false;
  let timer: ReturnType<typeof setTimeout> | null = null;
  let abort: AbortController | null = null;

  const setStatus = (s: StreamStatus) => {
    if (s !== status) {
      status = s;
      o.onStatus(s);
    }
  };
  const clearTimer = () => {
    if (timer !== null) clearTimeout(timer);
    timer = null;
  };
  const schedule = (gen: number, ms: number) => {
    clearTimer();
    timer = setTimeout(() => {
      timer = null;
      if (gen === generation && running) void connect(gen, false);
    }, ms);
  };
  const fail = (gen: number) => {
    if (gen !== generation || !running) return;
    failures += 1;
    gap = true;
    if (failures >= fallbackAfter) setStatus('polling');
    schedule(gen, backoffDelay(failures - 1, o.random, 1_000, o.maxBackoffMs ?? 60_000));
  };

  async function connect(gen: number, refreshed: boolean): Promise<void> {
    if (gen !== generation || !running) return;
    const token = o.getToken();
    if (!token) {
      setStatus('polling'); // signed out: wait for restart() with a new token
      return;
    }
    if (status !== 'live' && failures < fallbackAfter) setStatus('connecting');
    const ctrl = new AbortController();
    abort = ctrl;
    let res: Awaited<ReturnType<FetchLike>>;
    try {
      res = await doFetch(o.url, {
        method: 'GET',
        headers: { Authorization: `Bearer ${token}`, Accept: 'text/event-stream', 'X-LandBase-Client': 'web' },
        credentials: 'same-origin',
        cache: 'no-store',
        signal: ctrl.signal,
      });
    } catch {
      if (!ctrl.signal.aborted) fail(gen);
      return;
    }
    if (gen !== generation || !running) return;
    if (res.status === 401) {
      // Expired access token: one refresh (shared with the http client), then reconnect; a session that cannot refresh ends here.
      if (!refreshed && (await o.refresh())) {
        if (gen === generation && running) void connect(gen, true);
        return;
      }
      setStatus('polling');
      return;
    }
    if (PERMANENT.has(res.status)) {
      setStatus('polling');
      return;
    }
    if (!res.ok || !res.body) {
      fail(gen);
      return;
    }

    const openedAt = now();
    failures = 0;
    setStatus('live');
    if (everLive && gap) o.onResync?.();
    everLive = true;
    gap = false;
    let ended = false;
    try {
      const reader = res.body.getReader();
      const decoder = new TextDecoder();
      let buffer = '';
      for (;;) {
        const { value, done } = await reader.read();
        if (done) break;
        buffer += decoder.decode(value, { stream: true });
        const parsed = parseSse(buffer);
        buffer = parsed.rest;
        for (const m of parsed.messages) {
          if (m.event === 'notification') {
            try {
              o.onEvent(JSON.parse(m.data) as NotificationStreamEvent);
            } catch {
              /* malformed event: ignore, the next poll / event resyncs */
            }
          } else if (m.event === 'end') ended = true; // TOKEN_EXPIRED / SESSION_ENDED: reconnect; a 401 then refreshes the token
        }
      }
    } catch {
      /* network drop or abort */
    }
    if (ctrl.signal.aborted || gen !== generation || !running) return;
    gap = true;
    if (!ended && now() - openedAt < MIN_HEALTHY_MS) {
      fail(gen);
      return;
    }
    setStatus('connecting');
    schedule(gen, backoffDelay(0, o.random));
  }

  const halt = () => {
    generation += 1;
    clearTimer();
    abort?.abort();
    abort = null;
  };

  return {
    get status() {
      return status;
    },
    start() {
      if (running) return;
      running = true;
      failures = 0;
      void connect(++generation, false);
    },
    stop() {
      running = false;
      halt();
      setStatus('polling');
    },
    /** New access token (refresh, sign-in): drop the current connection and open a new one right away. */
    restart() {
      if (!running) return;
      halt();
      failures = 0;
      gap = gap || everLive;
      void connect(generation, false);
    },
  };
}
