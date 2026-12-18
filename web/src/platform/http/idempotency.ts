import { useRef } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';

/** A fresh Idempotency-Key (UUID v4 where the browser has it). */
export function newIdempotencyKey(): string {
  const c = globalThis.crypto as Crypto | undefined;
  if (c?.randomUUID) return c.randomUUID();
  const b = new Uint8Array(16);
  if (c?.getRandomValues) c.getRandomValues(b); else for (let i = 0; i < 16; i++) b[i] = Math.floor(Math.random() * 256);
  return Array.from(b, (x) => x.toString(16).padStart(2, '0')).join('');
}

/**
 * Mutation for POSTs that create money documents / holds / quotations (06 §1, ADR-053): one key per form session, kept across retries of the
 * same submission (a lost answer is replayed by the server instead of creating a second document) and renewed after a success.
 */
export function useIdempotentMutation<V, R>(fn: (v: V, idempotencyKey: string) => Promise<R>, invalidate: unknown[][]) {
  const key = useRef<string>(newIdempotencyKey());
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: V) => fn(v, key.current),
    onSuccess: () => {
      key.current = newIdempotencyKey();
      for (const k of invalidate) void qc.invalidateQueries({ queryKey: k });
    },
  });
}
