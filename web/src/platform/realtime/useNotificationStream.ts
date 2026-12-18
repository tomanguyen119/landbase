import { useEffect, useRef, useState } from 'react';
import { useAuthStore } from '../auth/authStore';
import { API_BASE, refreshAccessToken } from '../http/client';
import { createNotificationStream, type NotificationStreamEvent, type StreamStatus } from './notificationStream';

/**
 * Keeps one notification stream open while the component is mounted (ADR-071). Reconnects with backoff, reconnects at once after a token
 * refresh, and reports whether it is live so the caller can fall back to polling.
 */
export function useNotificationStream(onChange: (e: NotificationStreamEvent | null) => void): StreamStatus {
  const [status, setStatus] = useState<StreamStatus>('connecting');
  const handler = useRef(onChange);
  handler.current = onChange;

  useEffect(() => {
    if (typeof window === 'undefined' || typeof TextDecoder === 'undefined') {
      setStatus('polling');
      return undefined;
    }
    const stream = createNotificationStream({
      url: `${API_BASE}/me/notifications/stream`,
      getToken: () => useAuthStore.getState().accessToken,
      refresh: refreshAccessToken,
      onEvent: (e) => handler.current(e),
      onResync: () => handler.current(null),
      onStatus: setStatus,
    });
    stream.start();
    const unsubscribe = useAuthStore.subscribe((s, prev) => {
      if (s.accessToken !== prev.accessToken) stream.restart();
    });
    return () => {
      unsubscribe();
      stream.stop();
    };
  }, []);

  return status;
}
