import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import { Button, ErrorState, Input } from '../design-system';
import { http } from '../platform/http/client';
import { AuthLayout } from './AuthLayout';

const back = (label: string) => <Link to="/auth/login" className="rounded-sm text-primary hover:underline">{label}</Link>;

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
    <AuthLayout title={t('auth.forgot.title')} description={done ? undefined : t('auth.forgot.hint')} onSubmit={submit} footer={back(t('auth.forgot.back'))}>
      {done ? (
        <p className="rounded-md border border-success/30 bg-success-soft p-3 text-sm text-success-fg" role="status">{t('auth.forgot.sent')}</p>
      ) : (
        <>
          <Input label={t('auth.tenant')} autoComplete="organization" required value={form.tenantCode} onChange={(e) => setForm({ ...form, tenantCode: e.target.value })} />
          <Input label={t('auth.username')} autoComplete="username" required value={form.userName} onChange={(e) => setForm({ ...form, userName: e.target.value })} />
          {error !== null && <ErrorState error={error} />}
          <Button variant="primary" size="lg" type="submit" loading={busy}>{t('auth.forgot.submit')}</Button>
        </>
      )}
    </AuthLayout>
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
    <AuthLayout title={t('auth.reset.title')} onSubmit={submit} footer={back(t('auth.forgot.back'))}>
      {!tenantCode || !token ? (
        <p role="alert" className="rounded-md border border-danger/30 bg-danger-soft p-3 text-sm text-danger-fg">{t('errors.AUTH_RESET_TOKEN_INVALID')}</p>
      ) : done ? (
        <p className="rounded-md border border-success/30 bg-success-soft p-3 text-sm text-success-fg" role="status">{t('auth.reset.done')}</p>
      ) : (
        <>
          <Input label={t('auth.reset.newLabel')} type="password" autoComplete="new-password" required minLength={12} value={pw.next}
            onChange={(e) => setPw({ ...pw, next: e.target.value })} />
          <Input label={t('auth.reset.confirmLabel')} type="password" autoComplete="new-password" required value={pw.confirm}
            error={mismatch ? t('auth.reset.mismatch') : undefined} onChange={(e) => setPw({ ...pw, confirm: e.target.value })} />
          {error !== null && <ErrorState error={error} />}
          <Button variant="primary" size="lg" type="submit" loading={busy} disabled={mismatch}>{t('auth.reset.submit')}</Button>
        </>
      )}
    </AuthLayout>
  );
}
