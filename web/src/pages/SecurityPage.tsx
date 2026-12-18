import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, ErrorState, Field, Loading, PageHeader } from '../design-system';
import { http } from '../platform/http/client';

type MfaSetup = { secret: string; otpAuthUri: string };

/** Groups a base32 secret in blocks of four so it can be typed into an authenticator app. */
export const groupSecret = (s: string) => s.replace(/(.{4})/g, '$1 ').trim();

/** My account security (ADR-047): turn two-step sign-in with an authenticator app (TOTP) on or off. */
export function SecurityPage() {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const status = useQuery({ queryKey: ['auth', 'mfa'], queryFn: ({ signal }) => http.get<{ enabled: boolean; recoveryCodesLeft: number; required?: boolean }>('/auth/mfa', undefined, signal) });
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const [setup, setSetup] = useState<MfaSetup | null>(null);
  const [done, setDone] = useState<string | null>(null);
  const [codes, setCodes] = useState<string[] | null>(null);
  const refresh = () => qc.invalidateQueries({ queryKey: ['auth', 'mfa'] });
  const start = useMutation({ mutationFn: () => http.post<MfaSetup>('/auth/mfa/setup', { password }),
    onSuccess: (s) => { setSetup(s); setPassword(''); setDone(null); } });
  const enable = useMutation({ mutationFn: () => http.post<{ recoveryCodes: string[] }>('/auth/mfa/enable', { code }),
    onSuccess: (r) => { setSetup(null); setCode(''); setCodes(r.recoveryCodes); setDone(t('mfa.enabled')); void refresh(); } });
  const regenerate = useMutation({ mutationFn: () => http.post<{ recoveryCodes: string[] }>('/auth/mfa/recovery-codes', { password, code }),
    onSuccess: (r) => { setPassword(''); setCode(''); setCodes(r.recoveryCodes); setDone(null); void refresh(); } });
  const disable = useMutation({ mutationFn: () => http.post('/auth/mfa/disable', { password, code }),
    onSuccess: () => { setPassword(''); setCode(''); setDone(t('mfa.disabled')); void refresh(); } });
  const digits = (v: string) => setCode(v.replace(/\D/g, '').slice(0, 6));

  if (status.isPending) return <Loading />;
  if (status.isError) return <ErrorState error={status.error} onRetry={() => void status.refetch()} />;
  const on = status.data.enabled;
  return (
    <>
      <PageHeader title={t('auth.security')} />
      <Card title={t('mfa.title')}>
        {status.data?.required && !on && (
          <p role="alert" className="mb-2 rounded-md border border-warning bg-surface-2 p-2 text-sm">{t('mfa.requiredByRole')}</p>
        )}
        <p className="text-sm">{on ? t('mfa.on') : t('mfa.off')}</p>
        {done && <p role="status" className="mt-2 rounded bg-success-soft p-2 text-sm">{done}</p>}
        {codes && (
          <div className="mt-3 rounded border border-warning/40 bg-warning-soft p-3 text-sm">
            <p className="font-medium">{t('mfa.recoveryTitle')}</p>
            <p className="text-ink-muted">{t('mfa.recoveryHint')}</p>
            <ul className="mt-2 grid grid-cols-2 gap-1 font-mono">{codes.map((c) => <li key={c}>{c}</li>)}</ul>
            <Button className="mt-2" onClick={() => setCodes(null)}>{t('mfa.recoverySaved')}</Button>
          </div>
        )}
        {!on && !setup && (
          <form className="mt-3 grid max-w-sm gap-2" onSubmit={(e) => { e.preventDefault(); start.mutate(); }}>
            <p className="text-sm text-ink-muted">{t('mfa.startHint')}</p>
            <Field label={t('auth.passwordLabel')} type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
            {start.isError && <ErrorState error={start.error} />}
            <Button variant="primary" type="submit" loading={start.isPending}>{t('mfa.start')}</Button>
          </form>
        )}
        {!on && setup && (
          <form className="mt-3 grid max-w-md gap-2" onSubmit={(e) => { e.preventDefault(); enable.mutate(); }}>
            <p className="text-sm">{t('mfa.scan')}</p>
            <div className="text-sm"><span className="text-ink-muted">{t('mfa.secretKey')}: </span><code className="font-mono">{groupSecret(setup.secret)}</code></div>
            <a className="text-sm text-primary hover:underline" href={setup.otpAuthUri}>{t('mfa.openLink')}</a>
            <Field label={t('auth.otpLabel')} inputMode="numeric" autoComplete="one-time-code" required value={code} onChange={(e) => digits(e.target.value)} />
            {enable.isError && <ErrorState error={enable.error} />}
            <Button variant="primary" type="submit" loading={enable.isPending}>{t('mfa.confirm')}</Button>
          </form>
        )}
        {on && <p className="mt-2 text-sm">{t('mfa.recoveryLeft', { n: status.data.recoveryCodesLeft })}</p>}
        {on && (
          <form className="mt-3 grid max-w-sm gap-2" onSubmit={(e) => { e.preventDefault(); disable.mutate(); }}>
            <p className="text-sm text-ink-muted">{t('mfa.disableHint')} {t('mfa.lost')}</p>
            <Field label={t('auth.passwordLabel')} type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
            <Field label={t('auth.otpLabel')} inputMode="numeric" autoComplete="one-time-code" required value={code} onChange={(e) => digits(e.target.value)} />
            {disable.isError && <ErrorState error={disable.error} />}
            {regenerate.isError && <ErrorState error={regenerate.error} />}
            <div className="flex flex-wrap gap-2">
              <Button type="submit" loading={disable.isPending}>{t('mfa.disable')}</Button>
              <Button type="button" loading={regenerate.isPending} disabled={!password || code.length !== 6} onClick={() => regenerate.mutate()}>{t('mfa.recoveryNew')}</Button>
            </div>
          </form>
        )}
      </Card>
      <NotificationPreferences />
    </>
  );
}

/** Own choice (ADR-062): notification e-mails on / off. Password-reset mail is always sent. */
function NotificationPreferences() {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const pref = useQuery({ queryKey: ['auth', 'preferences'], queryFn: ({ signal }) => http.get<{ notifyByEmail: boolean }>('/auth/preferences', undefined, signal) });
  const save = useMutation({ mutationFn: (notifyByEmail: boolean) => http.put<{ notifyByEmail: boolean }>('/auth/preferences', { notifyByEmail }),
    onSuccess: (d) => qc.setQueryData(['auth', 'preferences'], d) });
  return (
    <Card title={t('prefs.title')}>
      {pref.isPending ? <Loading /> : pref.isError ? <ErrorState error={pref.error} onRetry={() => void pref.refetch()} /> : (
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={pref.data.notifyByEmail} disabled={save.isPending} onChange={(e) => save.mutate(e.target.checked)} />
          {t('prefs.notifyByEmail')}
        </label>
      )}
      <p className="mt-1 text-xs text-ink-muted">{t('prefs.hint')}</p>
      {save.isError && <ErrorState error={save.error} />}
    </Card>
  );
}
