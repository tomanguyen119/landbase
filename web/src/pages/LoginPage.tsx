import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { Button, ErrorState, Input } from '../design-system';
import { isAppRoute } from '../platform/auth/home';
import { login } from '../platform/auth/session';
import { isHttpError } from '../platform/http/errors';
import { AuthLayout } from './AuthLayout';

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
    <AuthLayout title={t('auth.title')} description={t('auth.brand.welcome')} onSubmit={submit}>
      <Input label={t('auth.tenant')} autoComplete="organization" required value={form.tenantCode} onChange={(e) => setForm({ ...form, tenantCode: e.target.value })} />
      <Input label={t('auth.username')} autoComplete="username" required value={form.userName} onChange={(e) => setForm({ ...form, userName: e.target.value })} />
      <Input label={t('auth.passwordLabel')} type="password" autoComplete="current-password" required value={form.password}
        onChange={(e) => setForm({ ...form, password: e.target.value })} />
      {needOtp && (
        <Input label={t('auth.otpLabel')} hint={t('auth.otpHint')} placeholder="123456" autoComplete="one-time-code" inputMode="text" maxLength={11} required autoFocus
          value={form.otpCode} onChange={(e) => setForm({ ...form, otpCode: e.target.value.replace(/[^0-9A-Za-z-]/g, '') })} />
      )}
      {error !== null && <ErrorState error={error} />}
      <Button variant="primary" size="lg" type="submit" loading={busy}>
        {t('auth.submit')}
      </Button>
      <Link to="/auth/forgot-password" className="self-center rounded-sm text-sm text-primary hover:underline">{t('auth.forgot.link')}</Link>
    </AuthLayout>
  );
}
