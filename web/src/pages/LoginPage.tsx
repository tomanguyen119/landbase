import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { Building2, Eye, EyeOff, KeyRound, LockKeyhole, QrCode as QrCodeIcon, UserRound } from 'lucide-react';
import { Button, ErrorState } from '../design-system';
import { PHONE_QUERY, useMediaQuery } from '../design-system/shell/useMediaQuery';
import { cx, focusRing } from '../design-system/utils';
import { isAppRoute } from '../platform/auth/home';
import type { QrLogin } from '../platform/auth/qrLogin';
import { acceptTokens, login } from '../platform/auth/session';
import { useSignInOptions } from '../platform/auth/signInOptions';
import { isHttpError } from '../platform/http/errors';
import { AuthInput, AuthLayout, authLink, authPrimaryButton } from './AuthLayout';
import { QrLoginPanel } from './QrLoginPanel';

type Mode = 'password' | 'qr';

/**
 * Sign-in (ADR-128): password or QR (approved on a phone that is already signed in). The tenant code is asked only when this address is not
 * bound to one tenant (GET /auth/options); while the answer loads the field stays hidden, and it appears if the server cannot be asked.
 * On a phone only the password form is offered – the QR is what the phone scans for a computer.
 */
export function LoginPage({ corner }: { corner?: ReactNode } = {}) {
  const { t } = useTranslation();
  const nav = useNavigate();
  const [params] = useSearchParams();
  const options = useSignInOptions();
  const phone = useMediaQuery(PHONE_QUERY);
  const [chosen, setMode] = useState<Mode>('password');
  const mode: Mode = phone || options?.qrLoginEnabled === false ? 'password' : chosen;
  const [form, setForm] = useState({ tenantCode: '', userName: '', password: '', otpCode: '' });
  const [show, setShow] = useState(false);
  const [needOtp, setNeedOtp] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const askTenant = options?.tenantCodeRequired === true;

  const go = (mustChangePassword: boolean) => {
    const next = params.get('next');
    nav(mustChangePassword ? '/auth/change-password' : isAppRoute(next) ? next : '/app', { replace: true });
  };

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const r = await login(askTenant ? form.tenantCode.trim() : '', form.userName.trim(), form.password, needOtp ? form.otpCode.trim() : undefined);
      go(r.mustChangePassword);
    } catch (err) {
      if (isHttpError(err) && err.code === 'AUTH_MFA_REQUIRED' && !needOtp) setNeedOtp(true);
      else setError(err);
    } finally {
      setBusy(false);
    }
  };

  const qrSignedIn = async (l: QrLogin) => {
    await acceptTokens(l);
    go(l.mustChangePassword);
  };

  const tabs: { id: Mode; label: string; icon: ReactNode }[] = [
    { id: 'password', label: t('auth.tabs.password'), icon: <KeyRound className="h-4 w-4" aria-hidden /> },
    { id: 'qr', label: t('auth.tabs.qr'), icon: <QrCodeIcon className="h-4 w-4" aria-hidden /> },
  ];
  const showTabs = !phone && options?.qrLoginEnabled !== false;

  return (
    <AuthLayout title={t('auth.title')} corner={corner}
      description={options?.tenantName ? <span>{t('auth.site', { name: options.tenantName })}</span> : t('auth.brand.welcome')}>
      {showTabs && (
        <div role="tablist" aria-label={t('auth.tabs.label')} className="grid grid-cols-2 gap-1 rounded-xl bg-[#E5EAF1]/70 p-1 dark:bg-surface-2"
          onKeyDown={(e) => {
            if (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') return;
            e.preventDefault();
            const next: Mode = mode === 'password' ? 'qr' : 'password';
            setMode(next);
            document.getElementById(`login-tab-${next}`)?.focus();
          }}>
          {tabs.map((tab) => {
            const selected = tab.id === mode;
            return (
              <button key={tab.id} id={`login-tab-${tab.id}`} type="button" role="tab" aria-selected={selected} aria-controls={`login-panel-${tab.id}`}
                tabIndex={selected ? 0 : -1} onClick={() => { setMode(tab.id); setError(null); }}
                className={cx('inline-flex h-10 items-center justify-center gap-2 rounded-lg text-sm font-semibold transition-colors duration-fast', focusRing,
                  selected ? 'bg-white text-[#0B1F3B] shadow-[0_2px_8px_-2px_rgba(11,31,59,0.25)] dark:bg-surface-elevated dark:text-ink'
                    : 'text-ink-muted hover:text-[#0B1F3B] dark:hover:text-ink')}>
                {tab.icon}
                {tab.label}
              </button>
            );
          })}
        </div>
      )}

      <div role={showTabs ? 'tabpanel' : undefined} id={`login-panel-${mode}`} aria-labelledby={showTabs ? `login-tab-${mode}` : undefined}>
        {mode === 'qr' ? (
          <QrLoginPanel onSignedIn={qrSignedIn} tenantCode={askTenant ? form.tenantCode.trim() || undefined : undefined} />
        ) : (
          <form onSubmit={submit} className="flex flex-col gap-4">
            {askTenant && (
              <AuthInput label={t('auth.tenant')} hint={t('auth.tenantHint')} placeholder={t('auth.tenantPlaceholder')} autoComplete="organization" required icon={<Building2 aria-hidden />}
                value={form.tenantCode} onChange={(e) => setForm({ ...form, tenantCode: e.target.value })} />
            )}
            <AuthInput label={t('auth.username')} placeholder={t('auth.usernamePlaceholder')} autoComplete="username" autoCapitalize="none"
              spellCheck={false} required icon={<UserRound aria-hidden />} value={form.userName} onChange={(e) => setForm({ ...form, userName: e.target.value })} />
            <AuthInput label={t('auth.passwordLabel')} placeholder={t('auth.passwordPlaceholder')} type={show ? 'text' : 'password'}
              autoComplete="current-password" required icon={<LockKeyhole aria-hidden />} value={form.password}
              onChange={(e) => setForm({ ...form, password: e.target.value })}
              trailing={(
                <button type="button" onClick={() => setShow((s) => !s)} aria-label={show ? t('auth.hidePassword') : t('auth.showPassword')} aria-pressed={show}
                  className={cx('flex h-9 w-9 items-center justify-center rounded-lg text-ink-muted hover:bg-[#E5EAF1]/70 hover:text-[#0B1F3B] dark:hover:bg-surface-2 dark:hover:text-ink', focusRing)}>
                  {show ? <EyeOff className="h-[18px] w-[18px]" aria-hidden /> : <Eye className="h-[18px] w-[18px]" aria-hidden />}
                </button>
              )} />
            <div className="-mt-1 flex justify-end">
              <Link to="/auth/forgot-password" className={cx(authLink, 'text-sm')}>
                {t('auth.forgot.link')}
              </Link>
            </div>
            {needOtp && (
              <AuthInput label={t('auth.otpLabel')} hint={t('auth.otpHint')} placeholder="123456" autoComplete="one-time-code" inputMode="text" maxLength={11} required
                autoFocus value={form.otpCode} onChange={(e) => setForm({ ...form, otpCode: e.target.value.replace(/[^0-9A-Za-z-]/g, '') })} />
            )}
            {error !== null && <ErrorState error={error} />}
            <Button variant="primary" size="lg" type="submit" loading={busy} className={authPrimaryButton}>
              {t('auth.submit')}
            </Button>
          </form>
        )}
      </div>
      <p className="border-t border-[#E5EAF1] pt-4 text-xs leading-relaxed text-ink-muted dark:border-line">{t('auth.securityNote')}</p>
    </AuthLayout>
  );
}
