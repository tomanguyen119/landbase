import { Logo } from '../design-system/Logo';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { Button, ErrorState, Field } from '../design-system';
import { isAppRoute } from '../platform/auth/home';
import { isHttpError } from '../platform/http/errors';
import { login } from '../platform/auth/session';

export function LoginPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const [params] = useSearchParams();
  const [form, setForm] = useState({ tenantCode: '', userName: '', password: '', otpCode: '' });
  const [needOtp, setNeedOtp] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const r = await login(form.tenantCode.trim(), form.userName.trim(), form.password, needOtp ? form.otpCode.trim() : undefined);
      const next = params.get('next');
      nav(r.mustChangePassword ? '/auth/change-password' : isAppRoute(next) ? next : '/app', { replace: true });
    } catch (err) {
      if (isHttpError(err) && err.code === 'AUTH_MFA_REQUIRED' && !needOtp) setNeedOtp(true);
      else setError(err);
    } finally {
      setBusy(false);
    }
  };

  return (
    <main className="flex min-h-screen items-center justify-center p-4">
      <form onSubmit={submit} className="flex w-full max-w-sm flex-col gap-4 rounded-lg border border-line bg-surface p-6 shadow-sm">
        <div>
          <div className="mb-3"><Logo tone="dark" /></div>
          <p className="mb-2 text-caption text-ink-muted">{t('auth.brandLine')}</p>
          <h1 className="text-lg font-semibold">{t('auth.title')}</h1>
        </div>
        <Field label={t('auth.tenant')} autoComplete="organization" required value={form.tenantCode} onChange={(e) => setForm({ ...form, tenantCode: e.target.value })} />
        <Field label={t('auth.username')} autoComplete="username" required value={form.userName} onChange={(e) => setForm({ ...form, userName: e.target.value })} />
        <Field label={t('auth.passwordLabel')} type="password" autoComplete="current-password" required value={form.password} onChange={(e) => setForm({ ...form, password: e.target.value })} />
        {needOtp && (
          <Field label={t('auth.otpLabel')} title={t('auth.otpHint')} placeholder="123456" autoComplete="one-time-code" maxLength={11} required autoFocus
            value={form.otpCode} onChange={(e) => setForm({ ...form, otpCode: e.target.value.replace(/[^0-9A-Za-z-]/g, '') })} />
        )}
        {needOtp && <p className="-mt-2 text-xs text-ink-muted">{t('auth.otpHint')}</p>}
        {error !== null && <ErrorState error={error} />}
        <Button variant="primary" type="submit" loading={busy}>
          {t('auth.submit')}
        </Button>
        <Link to="/auth/forgot-password" className="text-center text-sm text-primary hover:underline">{t('auth.forgot.link')}</Link>
      </form>
    </main>
  );
}
