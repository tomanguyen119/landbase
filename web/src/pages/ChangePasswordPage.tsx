import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useNavigate } from 'react-router';
import { Button, ErrorState, useToast } from '../design-system';
import { useAuthStore } from '../platform/auth/authStore';
import { homeOf, isAppRoute } from '../platform/auth/home';
import { changePassword } from '../platform/auth/session';
import { AuthInput, AuthLayout, authLink, authPrimaryButton } from './AuthLayout';

/**
 * Change password. The server forces it (mustChangePassword in the sign-in / refresh answer, kept in the auth store; RequireAuth sends the
 * user here) – only then the page says a change is required before continuing and offers no way back. Opened from the profile menu it is
 * a voluntary change with a "Quay lại" link.
 */
export function ChangePasswordPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const toast = useToast();
  const forced = useAuthStore((s) => s.mustChangePassword);
  const userType = useAuthStore((s) => s.me?.userType);
  const from = (useLocation().state as { from?: string } | null)?.from;
  // Voluntary change: back to the page it was opened from (security page), else the user's home.
  const home = isAppRoute(from) ? from : homeOf(userType ?? 'INTERNAL');
  const [f, setF] = useState({ current: '', next: '', confirm: '' });
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const mismatch = f.confirm.length > 0 && f.next !== f.confirm;

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (mismatch) return;
    setBusy(true);
    setError(null);
    try {
      await changePassword(f.current, f.next);
      toast.show({ title: t('auth.changed'), tone: 'success' });
      nav(forced ? homeOf(useAuthStore.getState().me?.userType ?? userType ?? 'INTERNAL') : home, { replace: true });
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };

  return (
    <AuthLayout title={t('auth.changePassword')} onSubmit={submit}
      description={forced ? <p role="alert">{t('auth.mustChange')}</p> : t('auth.changeVoluntary')}
      footer={!forced && <Link to={home} className={authLink}>{t('app.back')}</Link>}>
      <AuthInput label={t('auth.currentPasswordLabel')} type="password" autoComplete="current-password" required value={f.current}
        onChange={(e) => setF({ ...f, current: e.target.value })} />
      <AuthInput label={t('auth.newPasswordLabel')} type="password" autoComplete="new-password" required value={f.next}
        onChange={(e) => setF({ ...f, next: e.target.value })} />
      <AuthInput label={t('auth.confirmPasswordLabel')} type="password" autoComplete="new-password" required value={f.confirm}
        error={mismatch ? t('auth.mismatch') : undefined} onChange={(e) => setF({ ...f, confirm: e.target.value })} />
      {error !== null && <ErrorState error={error} />}
      <Button variant="primary" size="lg" type="submit" loading={busy} disabled={mismatch} className={authPrimaryButton}>
        {t('app.save')}
      </Button>
    </AuthLayout>
  );
}
