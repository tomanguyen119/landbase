import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Loader2, RefreshCw, Smartphone } from 'lucide-react';
import { Button } from '../design-system';
import { LogoMark } from '../design-system/Logo';
import { QrCode } from '../design-system/QrCode';
import { errorMessage } from '../platform/http/errorMessage';
import { isHttpError } from '../platform/http/errors';
import { qrApi, qrLoginLink, type QrLogin, type QrStart, type QrStatus } from '../platform/auth/qrLogin';

const POLL_MS = 2000;

function Spinner({ label }: { label: string }) {
  return (
    <span role="status" className="flex flex-col items-center gap-2 text-sm text-ink-muted">
      <Loader2 className="h-7 w-7 animate-spin text-[#0B1F3B] dark:text-[#5EC8E5]" aria-hidden />
      {label}
    </span>
  );
}
const ENDED: QrStatus[] = ['REJECTED', 'EXPIRED', 'CANCELLED', 'CONSUMED'];

/**
 * Computer side of QR sign-in (ADR-128). The QR holds only a one-time code (no token); this browser alone holds the poll secret that collects
 * the session after the signed-in phone approves with the matching number. Leaving the tab cancels the code on the server.
 */
export function QrLoginPanel({ onSignedIn, tenantCode }: { onSignedIn: (login: QrLogin) => Promise<void>; tenantCode?: string }) {
  const { t } = useTranslation();
  const [qr, setQr] = useState<QrStart | null>(null);
  const [status, setStatus] = useState<QrStatus | 'STARTING' | 'FAILED' | 'SIGNING_IN'>('STARTING');
  const [error, setError] = useState<unknown>(null);
  const [left, setLeft] = useState(0);
  const live = useRef<string | null>(null);   // poll secret of the code on screen
  const finish = useRef(onSignedIn);
  finish.current = onSignedIn;
  const active = status === 'PENDING' || status === 'SCANNED';

  /** A code that arrives after the panel was torn down (StrictMode re-mount, tab switch) is cancelled, never shown. */
  const start = useCallback(async (disposed?: () => boolean) => {
    setStatus('STARTING');
    setError(null);
    setQr(null);
    try {
      const r = await qrApi.start(tenantCode);
      if (disposed?.()) {
        void qrApi.cancel(r.pollSecret).catch(() => undefined);
        return;
      }
      live.current = r.pollSecret;
      setQr(r);
      setLeft(r.expiresInSeconds);
      setStatus('PENDING');
    } catch (e) {
      setError(e);
      setStatus('FAILED');
    }
  }, [tenantCode]);

  useEffect(() => {
    let disposed = false;
    void start(() => disposed);
    return () => {
      disposed = true;
      const s = live.current;
      live.current = null;
      if (s) void qrApi.cancel(s).catch(() => undefined);
    };
  }, [start]);

  useEffect(() => {
    if (!qr || !active) return;
    const deadline = Date.now() + qr.expiresInSeconds * 1000;
    const tick = setInterval(() => setLeft(Math.max(0, Math.round((deadline - Date.now()) / 1000))), 1000);
    let stop = false;
    let timer: ReturnType<typeof setTimeout>;
    const poll = async () => {
      if (stop || live.current !== qr.pollSecret) return;
      try {
        const r = await qrApi.poll(qr.pollSecret);
        if (stop) return;
        if (r.login) {
          // the poll that collects the session consumed the request: nothing to cancel any more
          live.current = null;
          stop = true;
          setStatus('SIGNING_IN');
          await finish.current(r.login);
          return;
        }
        setStatus(r.status);
        if (ENDED.includes(r.status)) {
          live.current = null;
          return;
        }
      } catch (e) {
        if (isHttpError(e) && (e.status === 401 || e.status === 429)) {
          live.current = null;
          setError(e.status === 429 ? e : null);
          setStatus(e.status === 429 ? 'FAILED' : 'EXPIRED');
          return;
        }
      }
      if (!stop) timer = setTimeout(poll, POLL_MS);
    };
    timer = setTimeout(poll, POLL_MS);
    return () => {
      stop = true;
      clearTimeout(timer);
      clearInterval(tick);
    };
  }, [qr, active]);

  const ended = status === 'FAILED' || ENDED.includes(status as QrStatus);
  const progress = qr ? Math.max(0, Math.min(1, left / qr.expiresInSeconds)) : 0;
  return (
    <div className="flex flex-col items-center gap-5">
      <ol className="w-full list-none space-y-2 text-sm text-ink-muted">
        {(['step1', 'step2', 'step3'] as const).map((k, i) => (
          <li key={k} className="flex gap-2.5">
            <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-[#0B1F3B] text-[0.7rem] font-semibold text-white dark:bg-[#D4AF6B] dark:text-[#0B1F3B]" aria-hidden>{i + 1}</span>
            <span>{t(`auth.qr.${k}`)}</span>
          </li>
        ))}
      </ol>

      <div className="relative flex h-[244px] w-[244px] items-center justify-center rounded-2xl border border-[#E5EAF1] bg-white p-4 shadow-[0_18px_40px_-28px_rgba(11,31,59,0.55)] dark:border-line">
        {status === 'STARTING' && <Spinner label={t('auth.qr.starting')} />}
        {qr && !ended && status !== 'STARTING' && (
          <div className={status === 'SCANNED' || status === 'SIGNING_IN' ? 'opacity-25 transition-opacity' : 'transition-opacity'}>
            <QrCode value={qrLoginLink(window.location.origin, qr.code)} size={210} label={t('auth.qr.codeLabel')} center={<LogoMark className="h-full w-full" />} />
          </div>
        )}
        {(status === 'SCANNED' || status === 'SIGNING_IN') && (
          <div className="absolute inset-0 flex items-center justify-center p-6 text-center text-sm font-medium text-[#0B1F3B]">
            {status === 'SIGNING_IN' ? <Spinner label={t('auth.qr.signingIn')} /> : (
              <span className="flex h-16 w-16 items-center justify-center rounded-full bg-[#0B1F3B] text-[#D4AF6B] shadow-lg" aria-hidden>
                <Smartphone className="h-8 w-8" />
              </span>
            )}
          </div>
        )}
        {ended && (
          <div className="flex flex-col items-center gap-4 p-4 text-center">
            <p className="text-sm text-ink-muted" role="status">
              {status === 'FAILED' ? (error ? errorMessage(error) : t('auth.qr.startFailed')) : t(`auth.qr.ended.${status as 'REJECTED'}`)}
            </p>
            <Button variant="secondary" icon={<RefreshCw className="h-4 w-4" aria-hidden />} onClick={() => void start()}>{t('auth.qr.newCode')}</Button>
          </div>
        )}
      </div>

      {qr && active && (
        <div className="flex w-full flex-col items-center gap-3">
          <p className="flex items-center gap-3 text-sm text-ink-muted">
            {t('auth.qr.match')}
            <span className="rounded-lg bg-[#0B1F3B] px-3.5 py-1 text-2xl font-bold tabular-nums tracking-wider text-[#D4AF6B]" aria-label={t('auth.qr.matchAria', { n: qr.matchNumber })}>
              {qr.matchNumber}
            </span>
          </p>
          <div className="h-1 w-full max-w-[244px] overflow-hidden rounded-full bg-[#E5EAF1] dark:bg-surface-2" aria-hidden>
            <div className="h-full rounded-full bg-[#5EC8E5] transition-[width] duration-1000 ease-linear" style={{ width: `${progress * 100}%` }} />
          </div>
          <p className="text-center text-sm text-ink-muted" role="status" aria-live="polite">
            {status === 'SCANNED' ? t('auth.qr.scanned', { n: qr.matchNumber }) : t('auth.qr.expiresIn', { s: left })}
          </p>
        </div>
      )}
    </div>
  );
}
