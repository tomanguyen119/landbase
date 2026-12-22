import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router';
import { Camera, MonitorSmartphone, RefreshCw } from 'lucide-react';
import { Button, Card, PageHeader } from '../design-system';
import { parseQrLoginLink, QR_APPROVE_PATH } from '../platform/auth/qrLogin';

/** Minimal typing for the browser's own QR reader (Chrome / Edge / Samsung Internet on Android). */
interface Detector { detect(src: CanvasImageSource): Promise<{ rawValue: string }[]> }
type DetectorCtor = { new (o: { formats: string[] }): Detector; getSupportedFormats?: () => Promise<string[]> };

const SCAN_EVERY_MS = 250;

async function makeDetector(): Promise<Detector | null> {
  const Native = (window as unknown as { BarcodeDetector?: DetectorCtor }).BarcodeDetector;
  if (!Native) return null;
  try {
    const formats = (await Native.getSupportedFormats?.()) ?? ['qr_code'];
    return formats.includes('qr_code') ? new Native({ formats: ['qr_code'] }) : null;
  } catch {
    return null;
  }
}

/**
 * Phone, signed in (ADR-128): scan the QR shown on the computer's sign-in screen with the camera, inside the app. The scanned link is checked
 * to belong to this site and then opened in the confirmation screen (/qr-login), where the number must be picked – nothing is approved here.
 * Where the browser has no built-in QR reader (iPhone Safari, Firefox) the page says to use the phone's camera app, which opens the same link.
 */
export function QrScanPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const video = useRef<HTMLVideoElement>(null);
  const stream = useRef<MediaStream | null>(null);
  const [state, setState] = useState<'starting' | 'scanning' | 'stopped'>('starting');
  const [problem, setProblem] = useState<string | null>(null);
  const [hint, setHint] = useState<string | null>(null);
  const [attempt, setAttempt] = useState(0);

  const stop = useCallback(() => {
    stream.current?.getTracks().forEach((tr) => tr.stop());
    stream.current = null;
  }, []);

  const handle = useCallback((text: string) => {
    const r = parseQrLoginLink(text, window.location.origin);
    if ('code' in r) {
      stop();
      nav({ pathname: QR_APPROVE_PATH, hash: `c=${r.code}` }, { replace: true });
      return true;
    }
    setHint(r.error === 'foreign' ? t('auth.qrScan.foreign', { host: r.host, own: window.location.host }) : t('auth.qrScan.notLogin'));
    return false;
  }, [nav, stop, t]);

  useEffect(() => {
    let alive = true;
    let timer: ReturnType<typeof setTimeout> | undefined;
    setProblem(null);
    setHint(null);
    setState('starting');
    (async () => {
      const detector = await makeDetector();
      if (!alive) return;
      if (!detector) { setProblem(t('auth.qrScan.unsupported')); setState('stopped'); return; }
      if (!window.isSecureContext || !navigator.mediaDevices?.getUserMedia) { setProblem(t('auth.qrScan.insecure')); setState('stopped'); return; }
      try {
        const s = await navigator.mediaDevices.getUserMedia({ video: { facingMode: { ideal: 'environment' } }, audio: false });
        if (!alive) { s.getTracks().forEach((tr) => tr.stop()); return; }
        stream.current = s;
        const v = video.current!;
        v.srcObject = s;
        await v.play().catch(() => undefined);
        setState('scanning');
        let last = '';
        const tick = async () => {
          if (!alive) return;
          if (v.readyState >= 2) {
            const text = (await detector.detect(v).catch(() => []))[0]?.rawValue ?? null;
            if (!alive) return;
            if (text && text !== last) {
              last = text;
              if (handle(text)) return;
            }
          }
          timer = setTimeout(tick, SCAN_EVERY_MS);
        };
        void tick();
      } catch (e) {
        if (!alive) return;
        const name = (e as { name?: string })?.name;
        setProblem(name === 'NotAllowedError' || name === 'SecurityError' ? t('auth.qrScan.denied') : t('auth.qrScan.noCamera'));
        setState('stopped');
      }
    })();
    return () => { alive = false; clearTimeout(timer); stop(); };   // leaving the page always releases the camera
  }, [attempt, handle, stop, t]);

  return (
    <div className="mx-auto flex w-full max-w-md flex-col gap-4">
      <PageHeader title={t('auth.qrScan.title')} />
      <Card className="flex flex-col gap-4 p-4 sm:p-6">
        <ol className="list-decimal space-y-1 pl-5 text-sm text-ink-muted">
          <li>{t('auth.qrScan.step1')}</li>
          <li>{t('auth.qrScan.step2')}</li>
          <li>{t('auth.qrScan.step3')}</li>
        </ol>
        <div className={`relative w-full overflow-hidden rounded-xl bg-[#0B1F3B] ${state === 'stopped' ? 'h-36' : 'aspect-square'}`}>
          <video ref={video} muted playsInline aria-label={t('auth.qrScan.video')} className="h-full w-full object-cover" />
          {state === 'scanning' && (
            <div className="pointer-events-none absolute inset-[14%] rounded-2xl border-4 border-[#D4AF6B] shadow-[0_0_0_9999px_rgba(11,31,59,.5)]" aria-hidden />
          )}
          {state !== 'scanning' && (
            <div className="absolute inset-0 flex items-center justify-center p-6 text-center text-sm text-[#E5EAF1]">
              {state === 'starting' ? t('auth.qrScan.starting') : <MonitorSmartphone className="h-10 w-10 opacity-70" aria-hidden />}
            </div>
          )}
        </div>
        <p className="sr-only" role="status" aria-live="polite">
          {t(state === 'scanning' ? 'auth.qrScan.scanning' : state === 'starting' ? 'auth.qrScan.starting' : 'auth.qrScan.stopped')}
        </p>
        {problem && <p className="flex gap-2 rounded-lg bg-info-soft p-3 text-sm text-info-fg"><Camera className="h-4 w-4 shrink-0" aria-hidden />{problem}</p>}
        {hint && <p role="alert" className="rounded-lg bg-danger-soft p-3 text-sm text-danger-fg">{hint}</p>}
        <Button variant="secondary" icon={<RefreshCw className="h-4 w-4" aria-hidden />} disabled={state === 'starting'} onClick={() => setAttempt((a) => a + 1)}>
          {t('auth.qrScan.retry')}
        </Button>
        <p className="text-xs text-ink-muted">{t('auth.qrScan.warn')}</p>
      </Card>
    </div>
  );
}
