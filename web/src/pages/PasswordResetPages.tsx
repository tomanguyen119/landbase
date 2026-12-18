import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import { Button, ErrorState, Field } from '../design-system';
import { http } from '../platform/http/client';

const shell = 'flex w-full max-w-sm flex-col gap-4 rounded-lg border border-line bg-surface p-6 shadow-sm';

/** Self-service reset, step 1 (ADR-055): the answer is the same whether or not the account exists. */
export function ForgotPasswordPage() {
  const { t } = useTranslation();
  const [form, setForm] = useState({ tenantCode: '', userName: '' });
  const [done, setDone] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await http.raw('/auth/password/forgot', { method: 'POST', body: { tenantCode: form.tenantCode.trim(), userName: form.userName.trim() }, anonymous: true });
      setDone(true);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };
  return (
    <main className="flex min-h-screen items-center justify-center p-4">
      <form onSubmit={submit} className={shell}>
        <h1 className="text-lg font-semibold">{t('auth.forgot.title')}</h1>
        {done ? (
          <p className="text-sm" role="status">{t('auth.forgot.sent')}</p>
        ) : (
          <>
            <p className="text-sm text-ink-muted">{t('auth.forgot.hint')}</p>
            <Field label={t('auth.tenant')} autoComplete="organization" required value={form.tenantCode} onChange={(e) => setForm({ ...form, tenantCode: e.target.value })} />
            <Field label={t('auth.username')} autoComplete="username" required value={form.userName} onChange={(e) => setForm({ ...form, userName: e.target.value })} />
            {error !== null && <ErrorState error={error} />}
            <Button variant="primary" type="submit" loading={busy}>{t('auth.forgot.submit')}</Button>
          </>
        )}
        <Link to="/auth/login" className="text-sm text-primary hover:underline">{t('auth.forgot.back')}</Link>
      </form>
    </main>
  );
}

/** Step 2: the link from the e-mail carries tenant and one-time token; the token is never stored by the browser. */
export function ResetPasswordPage() {
  const { t } = useTranslation();
  const [params] = useSearchParams();
  const tenantCode = params.get('tenant') ?? '';
  const token = params.get('token') ?? '';
  const [pw, setPw] = useState({ next: '', confirm: '' });
  const [done, setDone] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const mismatch = pw.confirm.length > 0 && pw.next !== pw.confirm;
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (pw.next !== pw.confirm) return;
    setBusy(true);
    setError(null);
    try {
      await http.raw('/auth/password/reset', { method: 'POST', body: { tenantCode, token, newPassword: pw.next }, anonymous: true });
      setDone(true);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };
  return (
    <main className="flex min-h-screen items-center justify-center p-4">
      <form onSubmit={submit} className={shell}>
        <h1 className="text-lg font-semibold">{t('auth.reset.title')}</h1>
        {!tenantCode || !token ? (
          <p className="text-sm text-danger">{t('errors.AUTH_RESET_TOKEN_INVALID')}</p>
        ) : done ? (
          <p className="text-sm" role="status">{t('auth.reset.done')}</p>
        ) : (
          <>
            <Field label={t('auth.reset.newLabel')} type="password" autoComplete="new-password" required minLength={12} value={pw.next}
              onChange={(e) => setPw({ ...pw, next: e.target.value })} />
            <Field label={t('auth.reset.confirmLabel')} type="password" autoComplete="new-password" required value={pw.confirm}
              onChange={(e) => setPw({ ...pw, confirm: e.target.value })} />
            {mismatch && <p className="-mt-2 text-xs text-danger">{t('auth.reset.mismatch')}</p>}
            {error !== null && <ErrorState error={error} />}
            <Button variant="primary" type="submit" loading={busy} disabled={mismatch}>{t('auth.reset.submit')}</Button>
          </>
        )}
        <Link to="/auth/login" className="text-sm text-primary hover:underline">{t('auth.forgot.back')}</Link>
      </form>
    </main>
  );
}
