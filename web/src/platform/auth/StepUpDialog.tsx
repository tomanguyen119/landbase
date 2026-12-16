import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState, Field } from '../../design-system';
import { registerStepUpHandler } from '../http/client';
import { stepUp } from './session';

/** Answers STEP_UP_REQUIRED (05 §6): asks for the password, calls /security/step-up, then the client retries the request once. */
export function StepUpDialog() {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const [password, setPassword] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const resolver = useRef<((ok: boolean) => void) | null>(null);

  useEffect(() => {
    registerStepUpHandler(
      () =>
        new Promise<boolean>((resolve) => {
          resolver.current = resolve;
          setPassword('');
          setError(null);
          setOpen(true);
        }),
    );
    return () => registerStepUpHandler(null);
  }, []);

  const finish = (ok: boolean) => {
    setOpen(false);
    resolver.current?.(ok);
    resolver.current = null;
  };

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      await stepUp(password);
      finish(true);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open={open} title={t('auth.stepUpTitle')} onClose={() => finish(false)}>
      <form onSubmit={submit} className="flex flex-col gap-3">
        <p className="text-sm text-ink-muted">{t('auth.stepUpHint')}</p>
        <Field label={t('auth.passwordLabel')} type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
        {error !== null && <ErrorState error={error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={() => finish(false)}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant="primary" loading={busy}>
            {t('app.confirm')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}
