import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { CircleCheck, CircleX, Clock, Globe, Monitor, ShieldAlert } from 'lucide-react';
import { Button, ErrorState, Loading } from '../design-system';
import { cx, focusRing } from '../design-system/utils';
import { sessionHint, useAuthStore } from '../platform/auth/authStore';
import { homeOf } from '../platform/auth/home';
import { codeFromHash, pendingQrCode, qrApi, QR_APPROVE_PATH, type QrScan } from '../platform/auth/qrLogin';
import { loadMe } from '../platform/auth/session';
import { refreshAccessToken } from '../platform/http/client';
import { AuthLayout, authLink } from './AuthLayout';

type State =
  | { kind: 'checking' }
  | { kind: 'noCode' }
  | { kind: 'ready'; scan: QrScan }
  | { kind: 'approved' }
  | { kind: 'rejected' }
  | { kind: 'failed'; error: unknown };

const time = (iso: string) => new Date(iso).toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit', second: '2-digit' });

/**
 * Phone side of QR sign-in (ADR-128), opened by scanning the computer's QR with the phone camera (`/qr-login#c=<code>`) or from the in-app
 * scanner. The code is taken out of the address bar at once and kept for this tab only while the user signs in first. The user sees where
 * the request comes from, must pick the number shown on the computer (a wrong pick cancels the request) and can refuse it.
 */
export function QrApprovePage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const [state, setState] = useState<State>({ kind: 'checking' });
  const [busy, setBusy] = useState<number | 'reject' | null>(null);
  const code = useRef<string | null>(null);
  const userType = useAuthStore((s) => s.me?.userType);

  useEffect(() => {
    let alive = true;
    const fromHash = codeFromHash(window.location.hash);
    if (fromHash) {
      pendingQrCode.set(fromHash);
      window.history.replaceState(window.history.state, '', QR_APPROVE_PATH);   // never leave the code in the address bar / history
    }
    code.current = fromHash ?? pendingQrCode.get();
    if (!code.current) {
      setState({ kind: 'noCode' });
      return;
    }
    (async () => {
      try {
        const store = useAuthStore.getState();
        const signedIn = store.accessToken ? true : sessionHint.has() ? await refreshAccessToken() : false;
        if (!alive) return;
        if (!signedIn) {
          nav(`/auth/login?next=${encodeURIComponent(QR_APPROVE_PATH)}`, { replace: true });
          return;
        }
        if (useAuthStore.getState().mustChangePassword) {
          nav('/auth/change-password', { replace: true });
          return;
        }
        if (!useAuthStore.getState().me) await loadMe();
        const scan = await qrApi.scan(code.current!);
        if (alive) setState({ kind: 'ready', scan });
      } catch (e) {
        if (!alive) return;
        pendingQrCode.clear();
        setState({ kind: 'failed', error: e });
      }
    })();
    return () => {
      alive = false;
    };
  }, [nav]);

  const approve = async (n: number) => {
    if (!code.current) return;
    setBusy(n);
    try {
      await qrApi.approve(code.current, n);
      setState({ kind: 'approved' });
    } catch (e) {
      setState({ kind: 'failed', error: e });
    } finally {
      pendingQrCode.clear();
      setBusy(null);
    }
  };

  const reject = async () => {
    if (!code.current) return;
    setBusy('reject');
    try {
      await qrApi.reject(code.current);
      setState({ kind: 'rejected' });
    } catch (e) {
      setState({ kind: 'failed', error: e });
    } finally {
      pendingQrCode.clear();
      setBusy(null);
    }
  };

  const home = <Link to={homeOf(userType ?? 'INTERNAL')} className={authLink}>{t('auth.qrApprove.home')}</Link>;

  if (state.kind === 'approved' || state.kind === 'rejected') {
    const ok = state.kind === 'approved';
    return (
      <AuthLayout title={t(ok ? 'auth.qrApprove.approvedTitle' : 'auth.qrApprove.rejectedTitle')} footer={home}>
        <div role="status" className="flex flex-col items-center gap-3 py-2 text-center">
          {ok ? <CircleCheck className="h-14 w-14 text-success" aria-hidden /> : <CircleX className="h-14 w-14 text-ink-muted" aria-hidden />}
          <p className="text-sm text-ink-muted">{t(ok ? 'auth.qrApprove.approved' : 'auth.qrApprove.rejected')}</p>
        </div>
      </AuthLayout>
    );
  }

  return (
    <AuthLayout title={t('auth.qrApprove.title')} description={state.kind === 'ready' ? t('auth.qrApprove.lead') : undefined}
      footer={state.kind === 'ready' ? undefined : home}>
      {state.kind === 'checking' && <Loading label={t('auth.qrApprove.checking')} />}
      {state.kind === 'noCode' && <p role="alert" className="text-sm text-ink-muted">{t('auth.qrApprove.noCode')}</p>}
      {state.kind === 'failed' && (
        <>
          <p className="text-sm font-medium text-ink">{t('auth.qrApprove.failedTitle')}</p>
          <ErrorState error={state.error} />
        </>
      )}
      {state.kind === 'ready' && (
        <>
          <dl className="grid gap-2.5 rounded-xl border border-[#E5EAF1] bg-[#F8FAFC] p-4 text-sm dark:border-line dark:bg-surface-2">
            <Row icon={<Monitor aria-hidden />} label={t('auth.qrApprove.device')} value={state.scan.device ?? t('auth.qrApprove.unknown')} />
            <Row icon={<Globe aria-hidden />} label={t('auth.qrApprove.ip')} value={state.scan.requestIp ?? t('auth.qrApprove.unknown')} />
            <Row icon={<Clock aria-hidden />} label={t('auth.qrApprove.time')} value={time(state.scan.createdAt)} />
          </dl>
          <fieldset className="flex flex-col gap-3">
            <legend className="mb-3 text-sm font-semibold text-[#0B1F3B] dark:text-ink">{t('auth.qrApprove.pick')}</legend>
            <div className="grid grid-cols-3 gap-3">
              {state.scan.numberChoices.map((n) => (
                <button key={n} type="button" disabled={busy !== null} onClick={() => void approve(n)} aria-label={t('auth.qrApprove.choice', { n })}
                  className={cx('flex h-16 items-center justify-center rounded-xl border-2 border-[#0B1F3B]/15 bg-white text-2xl font-bold tabular-nums text-[#0B1F3B]',
                    'transition-colors hover:border-[#D4AF6B] hover:bg-[#D4AF6B]/10 disabled:opacity-60 dark:border-line dark:bg-surface dark:text-ink', focusRing,
                    busy === n && 'border-[#D4AF6B] bg-[#D4AF6B]/15')}>
                  {n}
                </button>
              ))}
            </div>
            <p className="text-xs text-ink-muted">{t('auth.qrApprove.pickHint')}</p>
          </fieldset>
          <p className="flex gap-2 rounded-xl bg-warning-soft p-3 text-xs leading-relaxed text-warning-fg">
            <ShieldAlert className="h-4 w-4 shrink-0" aria-hidden />
            {t('auth.qrApprove.warn')}
          </p>
          <Button variant="secondary" size="lg" loading={busy === 'reject'} disabled={busy !== null} onClick={() => void reject()}
            className="h-12 w-full rounded-xl !border-danger/40 !text-danger-fg hover:!border-danger/60 hover:!bg-danger-soft">
            {t('auth.qrApprove.reject')}
          </Button>
        </>
      )}
    </AuthLayout>
  );
}

function Row({ icon, label, value }: { icon: React.ReactNode; label: string; value: string }) {
  return (
    <div className="flex items-center gap-3">
      <span className="flex text-ink-subtle [&>svg]:h-4 [&>svg]:w-4">{icon}</span>
      <dt className="w-24 shrink-0 text-ink-muted">{label}</dt>
      <dd className="min-w-0 truncate font-medium text-ink">{value}</dd>
    </div>
  );
}
