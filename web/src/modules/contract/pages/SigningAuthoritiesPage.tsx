import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { UserPicker } from '../../../platform/pickers';
import { SIGNING_SCOPES, type SigningAuthority, useCreateSigningAuthority, useSigningAuthorities, useSigningAuthorityAction } from '../api';
import { CtrStatus, FileInput, businessToday, inputCls, useWorkingLegalEntity } from './shared';
import { DateField } from '../../../design-system/DateInput';

/** Who may sign which documents for the legal entity, up to what amount (maker–checker; nobody authorises themselves). */
export function SigningAuthoritiesPage() {
  const { t } = useTranslation();
  const canManage = useCan('core.signingauthority.manage');
  const [status, setStatus] = useState('');
  const q = useSigningAuthorities({ status: status || undefined });
  const [dialog, setDialog] = useState(false);
  return (
    <>
      <PageHeader title={t('ctr.authority.list')} actions={canManage && <Button variant="primary" onClick={() => setDialog(true)}>{t('ctr.authority.create')}</Button>} />
      <p className="mb-3 text-sm text-ink-muted">{t('ctr.authority.pageHint')}</p>
      <div className="mb-3 text-sm">
        <select aria-label={t('ctr.statusLabel')} className={inputCls} value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">{t('ctr.all')}</option>
          {['PENDING_APPROVAL', 'ACTIVE', 'REVOKED'].map((s) => <option key={s} value={s}>{t(`ctr.status.${s}`)}</option>)}
        </select>
      </div>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0 ? (
        <EmptyState>{t('ctr.authority.empty')}</EmptyState>
      ) : (
        <div className="lb-table-wrap">
          <table className="w-full text-sm">
            <thead className="bg-surface-2 text-left text-ink-muted">
              <tr>
                <th className="px-3 py-2 font-medium">{t('ctr.authority.user')}</th>
                <th className="px-3 py-2 font-medium">{t('ctr.authority.scope')}</th>
                <th className="px-3 py-2 text-right font-medium">{t('ctr.authority.maxAmount')}</th>
                <th className="px-3 py-2 font-medium">{t('ctr.authority.docNo')}</th>
                <th className="px-3 py-2 font-medium">{t('ctr.authority.valid')}</th>
                <th className="px-3 py-2 font-medium">{t('ctr.statusLabel')}</th>
                <th className="px-3 py-2" />
              </tr>
            </thead>
            <tbody>{q.data.map((a) => <AuthorityRow key={a.id} a={a} canManage={canManage} />)}</tbody>
          </table>
        </div>
      )}
      {dialog && <AuthorityDialog onClose={() => setDialog(false)} />}
    </>
  );
}

function AuthorityRow({ a, canManage }: { a: SigningAuthority; canManage: boolean }) {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me)?.userId ?? null;
  const m = useSigningAuthorityAction();
  const canApprove = canManage && a.status === 'PENDING_APPROVAL' && me !== a.createdBy && me !== a.userId;
  const canRevoke = canManage && a.status !== 'REVOKED';
  return (
    <tr className="border-t border-line align-top">
      <td className="px-3 py-2">{a.userName ?? `#${a.userId}`}</td>
      <td className="px-3 py-2">{t(`ctr.scope.${a.documentScope}`, { defaultValue: a.documentScope })}</td>
      <td className="px-3 py-2 text-right">{a.maxAmount === null ? t('ctr.authority.unlimited') : formatVnd(a.maxAmount)}</td>
      <td className="px-3 py-2 font-mono">{a.authorizationDocNo}</td>
      <td className="px-3 py-2">{formatDate(a.validFrom)}{a.validTo && ` – ${formatDate(a.validTo)}`}</td>
      <td className="px-3 py-2"><CtrStatus status={a.status} t={t} />{a.revokeReason && <div className="text-xs text-ink-muted">{a.revokeReason}</div>}</td>
      <td className="px-3 py-2">
        <span className="flex flex-wrap justify-end gap-2">
          {canApprove && <Button variant="primary" loading={m.isPending} onClick={() => m.mutate({ id: a.id, action: 'approve' })}>{t('ctr.authority.approve')}</Button>}
          {canRevoke && (
            <Button loading={m.isPending} onClick={() => {
              const reason = window.prompt(t('ctr.authority.revokeReason'));
              if (reason && reason.trim().length >= 5) m.mutate({ id: a.id, action: 'revoke', reason: reason.trim() });
            }}>{t('ctr.authority.revoke')}</Button>
          )}
          {m.isError && <ErrorState error={m.error} />}
        </span>
      </td>
    </tr>
  );
}

function AuthorityDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const le = useWorkingLegalEntity();
  const m = useCreateSigningAuthority();
  const [f, setF] = useState({ userId: '', scope: 'SALE_CONTRACT', maxAmount: '', docNo: '', from: businessToday(), to: '' });
  const [file, setFile] = useState<File | null>(null);
  const [uploadError, setUploadError] = useState<unknown>(null);
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  const invalid = !le || !f.userId || !f.docNo.trim() || !file;
  return (
    <Dialog open title={t('ctr.authority.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={async (e) => {
        e.preventDefault();
        if (invalid || !file || !le) return;
        setUploadError(null);
        try {
          const doc = await uploadDocument(file, { title: `${t('ctr.authority.docTitle')} ${f.docNo.trim()}`, category: 'LEGAL', confidentiality: 'INTERNAL' });
          m.mutate({ legalEntityId: le, userId: Number(f.userId), documentScope: f.scope, maxAmount: f.maxAmount ? Number(f.maxAmount) : undefined,
            authorizationDocNo: f.docNo.trim(), documentId: doc.id, validFrom: f.from, validTo: f.to || undefined }, { onSuccess: onClose });
        } catch (err) {
          setUploadError(err);
        }
      }}>
        {!le && <p className="text-sm text-warning">{t('ctr.chooseLegalEntity')}</p>}
        <UserPicker label={t('pickers.label.authorizedUser')} value={f.userId ? Number(f.userId) : null} onChange={(v) => setF({ ...f, userId: v === null ? '' : String(v) })} required />
        <select aria-label={t('ctr.authority.scope')} className={inputCls} value={f.scope} onChange={set('scope')}>
          {SIGNING_SCOPES.map((s) => <option key={s} value={s}>{t(`ctr.scope.${s}`)}</option>)}
        </select>
        <Field label={t('ctr.authority.maxAmount')} inputMode="numeric" value={f.maxAmount} onChange={(e) => setF({ ...f, maxAmount: e.target.value.replace(/[^\d]/g, '') })} />
        <Field label={t('ctr.authority.docNo')} value={f.docNo} onChange={set('docNo')} maxLength={100} required />
        <DateField label={t('ctr.template.effectiveFrom')} value={f.from} onChange={set('from')} required />
        <DateField label={t('ctr.template.effectiveTo')} value={f.to} onChange={set('to')} />
        <FileInput label={t('ctr.authority.file')} onChange={setFile} />
        <p className="text-xs text-ink-muted">{t('ctr.authority.hint')}</p>
        {uploadError !== null && <ErrorState error={uploadError} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={invalid}>{t('ctr.authority.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
