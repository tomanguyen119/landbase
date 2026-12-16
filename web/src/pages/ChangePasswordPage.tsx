import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router';
import { Button, ErrorState, Field } from '../design-system';
import { changePassword } from '../platform/auth/session';

export function ChangePasswordPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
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
      nav('/app', { replace: true });
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };

  return (
    <main className="flex min-h-screen items-center justify-center p-4">
      <form onSubmit={submit} className="flex w-full max-w-sm flex-col gap-4 rounded-lg border border-line bg-surface p-6 shadow-sm">
        <h1 className="text-lg font-semibold">{t('auth.changePassword')}</h1>
        <p className="text-sm text-ink-muted">{t('auth.mustChange')}</p>
        <Field label={t('auth.currentPasswordLabel')} type="password" autoComplete="current-password" required value={f.current} onChange={(e) => setF({ ...f, current: e.target.value })} />
        <Field label={t('auth.newPasswordLabel')} type="password" autoComplete="new-password" required value={f.next} onChange={(e) => setF({ ...f, next: e.target.value })} />
        <Field label={t('auth.confirmPasswordLabel')} type="password" autoComplete="new-password" required value={f.confirm} error={mismatch ? t('auth.mismatch') : undefined} onChange={(e) => setF({ ...f, confirm: e.target.value })} />
        {error !== null && <ErrorState error={error} />}
        <Button variant="primary" type="submit" loading={busy} disabled={mismatch}>
          {t('app.save')}
        </Button>
      </form>
    </main>
  );
}
