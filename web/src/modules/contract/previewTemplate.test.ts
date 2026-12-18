import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { previewTemplate } from './api';
import { fileNameFromDisposition, registerStepUpHandler } from '../../platform/http/client';
import { useAuthStore } from '../../platform/auth/authStore';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';
import { HttpError } from '../../platform/http/errors';

type Call = { url: string; init: RequestInit };

const docx = () =>
  new Response(new Uint8Array([0x50, 0x4b, 3, 4]), {
    status: 200,
    headers: {
      'Content-Type': 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
      'Content-Disposition': "attachment; filename=XEM_THU_TTDC_v1.docx; filename*=UTF-8''XEM_THU_TTDC_v1_A-1201.docx",
    },
  });
const envelope = (status: number, code: string, message = code) =>
  new Response(JSON.stringify({ success: false, data: null, error: { code, message }, traceId: 'tr-1' }), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
const refreshed = (token: string) =>
  new Response(JSON.stringify({ success: true, data: { accessToken: token, mustChangePassword: false }, error: null, traceId: null }), { status: 200 });

function stubFetch(responses: Array<() => Response>) {
  const calls: Call[] = [];
  vi.stubGlobal('fetch', vi.fn(async (url: string, init: RequestInit) => {
    calls.push({ url, init });
    const next = responses.shift();
    if (!next) throw new Error(`unexpected call ${url}`);
    return next();
  }));
  return calls;
}
const header = (c: Call | undefined, name: string) => (c!.init.headers as Record<string, string>)[name];

describe('previewTemplate (ADR-085) goes through the shared API client', () => {
  beforeEach(() => {
    useAuthStore.getState().setToken('old-token');
    useLegalEntityStore.getState().setCurrent('7');
  });
  afterEach(() => {
    registerStepUpHandler(null);
    vi.unstubAllGlobals();
    useAuthStore.getState().clear();
  });

  it('returns the merged file with the server file name and sends the usual headers', async () => {
    const calls = stubFetch([docx]);
    const { blob, fileName } = await previewTemplate(12, 345);
    expect(fileName).toBe('XEM_THU_TTDC_v1_A-1201.docx');
    expect(blob.size).toBe(4);
    expect(calls).toHaveLength(1);
    expect(calls[0]!.url).toBe('/api/v1/ctr/templates/12/preview');
    expect(calls[0]!.init.method).toBe('POST');
    expect(JSON.parse(calls[0]!.init.body as string)).toEqual({ recordId: 345 });
    expect(header(calls[0], 'Authorization')).toBe('Bearer old-token');
    expect(header(calls[0], 'X-Legal-Entity-Id')).toBe('7');
    expect(header(calls[0], 'Idempotency-Key')).toMatch(/^[A-Za-z0-9_-]{16,64}$/);
  });

  it('refreshes an expired access token once and retries with the new one (same Idempotency-Key)', async () => {
    const calls = stubFetch([() => envelope(401, 'UNAUTHORIZED'), () => refreshed('new-token'), docx]);
    const { fileName } = await previewTemplate(12, 345);
    expect(fileName).toBe('XEM_THU_TTDC_v1_A-1201.docx');
    expect(calls.map((c) => c.url)).toEqual(['/api/v1/ctr/templates/12/preview', '/api/v1/auth/refresh', '/api/v1/ctr/templates/12/preview']);
    expect(header(calls[2], 'Authorization')).toBe('Bearer new-token');
    expect(header(calls[2], 'Idempotency-Key')).toBe(header(calls[0], 'Idempotency-Key'));
  });

  it('opens the step-up prompt on STEP_UP_REQUIRED (a template printing personal data) and retries after it', async () => {
    const stepUp = vi.fn(async () => true);
    registerStepUpHandler(stepUp);
    const calls = stubFetch([() => envelope(403, 'STEP_UP_REQUIRED', 'Cần xác thực lại'), docx]);
    const { blob } = await previewTemplate(12, 345);
    expect(stepUp).toHaveBeenCalledTimes(1);
    expect(blob.size).toBe(4);
    expect(calls).toHaveLength(2);
  });

  it('throws the server error from the envelope (code, message, trace id)', async () => {
    stubFetch([() => envelope(403, 'DOCGEN_PII_FORBIDDEN', 'Mẫu này in thông tin cá nhân')]);
    const err = await previewTemplate(12, 345).catch((e: unknown) => e);
    expect(err).toBeInstanceOf(HttpError);
    expect((err as HttpError).code).toBe('DOCGEN_PII_FORBIDDEN');
    expect((err as HttpError).message).toBe('Mẫu này in thông tin cá nhân');
    expect((err as HttpError).traceId).toBe('tr-1');
  });

  it('falls back to a generated name when the server sends none', async () => {
    stubFetch([() => new Response(new Uint8Array([1]), { status: 200 })]);
    expect((await previewTemplate(9, 1)).fileName).toBe('preview-9.docx');
  });
});

describe('fileNameFromDisposition', () => {
  it('prefers the RFC 5987 name and decodes it', () => {
    expect(fileNameFromDisposition("attachment; filename=a.docx; filename*=UTF-8''H%C4%90MB%20A.docx")).toBe('HĐMB A.docx');
    expect(fileNameFromDisposition('attachment; filename="b.docx"')).toBe('b.docx');
    expect(fileNameFromDisposition(null)).toBeNull();
  });
});
