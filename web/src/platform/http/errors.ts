export type ApiError = { code: string; message: string; details?: Record<string, string[]> | null };
export type ApiEnvelope<T> = { success: boolean; data: T | null; error: ApiError | null; traceId: string | null };

/** An error the server returned in the standard envelope (06 §1.3); keeps code, details and traceId for support. */
export class HttpError extends Error {
  constructor(
    public readonly status: number,
    public readonly code: string,
    message: string,
    public readonly details?: Record<string, string[]> | null,
    public readonly traceId?: string | null,
  ) {
    super(message);
  }
}

export const isHttpError = (e: unknown): e is HttpError => e instanceof HttpError;
