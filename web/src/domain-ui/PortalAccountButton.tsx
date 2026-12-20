import { useMutation } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState, Field } from '../design-system';
import { http } from '../platform/http/client';
import { useCan } from '../platform/permissions/useCan';

export type PortalAccountRequest = { userType: 'CUSTOMER' | 'AGENCY' | 'VENDOR'; customerId?: number; partnerId?: number; userName: string; email: string;
  fullName: string; phone?: string; initialPassword: string; legalEntityIds: number[] };

/** Who the account belongs to: a customer, an agency partner or a supplier (ADR-046; the supplier's id goes in partnerId). */
export type PortalOwner = { userType: 'CUSTOMER'; customerId: number } | { userType: 'AGENCY' | 'VENDOR'; partnerId: number };

/** Builds the request for POST /core/portal-users (ADR-043/044/046): exactly one owner, trimmed text, no duplicate legal entities. */
export function toPortalAccountRequest(owner: PortalOwner,
  form: { userName: string; email: string; fullName: string; initialPassword: string }, legalEntityIds: number[]): PortalAccountRequest {
  return { ...owner, userName: form.userName.trim(), email: form.email.trim(), fullName: form.fullName.trim(), initialPassword: form.initialPassword,
    legalEntityIds: [...new Set(legalEntityIds)] };
}

/**
 * Opens a portal account for a customer or an agency partner (needs core.user.manage, a critical permission with step-up). The person must
 * change the initial password at first sign-in; the server checks that the customer / partner belongs to the legal entities given.
 */
export function PortalAccountButton({ owner, legalEntityIds, defaultName }: {
  owner: PortalOwner; legalEntityIds: number[]; defaultName: string;
}) {
  const { t } = useTranslation();
  const can = useCan('core.user.manage');
  const [open, setOpen] = useState(false);
  const [form, setForm] = useState({ userName: '', email: '', fullName: defaultName, initialPassword: '' });
  const create = useMutation({ mutationFn: (v: PortalAccountRequest) => http.post<{ id: number }>('/core/portal-users', v) });
  if (!can) return null;
  return (
    <>
      <Button onClick={() => { create.reset(); setOpen(true); }}>{t('portalAccount.open')}</Button>
      <Dialog open={open} title={t('portalAccount.title')} onClose={() => setOpen(false)}>
        {create.isSuccess ? <p role="status" className="rounded-md bg-success-soft p-3 text-sm text-success-fg">{t('portalAccount.done')}</p> : (
          <form className="grid gap-3" onSubmit={(e) => {
            e.preventDefault();
            create.mutate(toPortalAccountRequest(owner, form, legalEntityIds));
          }}>
            <p className="text-footnote text-ink-muted">{t('portalAccount.hint')}</p>
            <Field label={t('auth.username')} required value={form.userName} onChange={(e) => setForm({ ...form, userName: e.target.value })} />
            <Field label="Email" type="email" required value={form.email} onChange={(e) => setForm({ ...form, email: e.target.value })} />
            <Field label={t('portalAccount.fullName')} required value={form.fullName} onChange={(e) => setForm({ ...form, fullName: e.target.value })} />
            <Field label={t('portalAccount.initialPassword')} type="password" required autoComplete="new-password" value={form.initialPassword}
              onChange={(e) => setForm({ ...form, initialPassword: e.target.value })} />
            {create.isError && <ErrorState error={create.error} />}
            <div className="flex justify-end"><Button variant="primary" type="submit" loading={create.isPending}>{t('portalAccount.create')}</Button></div>
          </form>
        )}
      </Dialog>
    </>
  );
}
