import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Button, DataTable, DatePicker, Dialog, ErrorState, FilterBar, Input, PageHeader, Select, useToast, type DataColumn,
} from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { UserPicker } from '../../../platform/pickers';
import { SIGNING_SCOPES, type SigningAuthority, useCreateSigningAuthority, useSigningAuthorities, useSigningAuthorityAction } from '../api';
import { useReasonPrompt } from '../components/useReasonPrompt';
import { CtrStatus, FileInput, businessToday, useWorkingLegalEntity } from './shared';

const AUTHORITY_STATUSES = ['PENDING_APPROVAL', 'ACTIVE', 'REVOKED'] as const;

/** Who may sign which documents for the legal entity, up to what amount (maker–checker; nobody authorises themselves). */
export function SigningAuthoritiesPage() {
  const { t } = useTranslation();
  const canManage = useCan('core.signingauthority.manage');
  const [status, setStatus] = useState('');
  const q = useSigningAuthorities({ status: status || undefined });
  const [dialog, setDialog] = useState(false);
  const columns: DataColumn<SigningAuthority>[] = [
    { key: 'user', header: t('ctr.authority.user'), cell: (a) => a.userName ?? `#${a.userId}` },
    { key: 'scope', header: t('ctr.authority.scope'), cell: (a) => t(`ctr.scope.${a.documentScope}`, { defaultValue: a.documentScope }) },
    { key: 'maxAmount', header: t('ctr.authority.maxAmount'), numeric: true, cell: (a) => (a.maxAmount === null ? t('ctr.authority.unlimited') : formatVnd(a.maxAmount)) },
    { key: 'docNo', header: t('ctr.authority.docNo'), cell: (a) => <span className="num">{a.authorizationDocNo}</span> },
    { key: 'valid', header: t('ctr.authority.valid'), numeric: true, cell: (a) => <>{formatDate(a.validFrom)}{a.validTo && ` – ${formatDate(a.validTo)}`}</> },
    { key: 'status', header: t('ctr.statusLabel'), cell: (a) => (
      <><CtrStatus status={a.status} t={t} />{a.revokeReason && <div className="mt-0.5 text-caption text-ink-muted">{a.revokeReason}</div>}</>
    ) },
    { key: 'actions', header: <span className="sr-only">{t('ctr.actions')}</span>, align: 'right', cell: (a) => <AuthorityActions a={a} canManage={canManage} /> },
  ];
  return (
    <>
      <PageHeader title={t('ctr.authority.list')} description={t('ctr.authority.pageHint')}
        actions={canManage && <Button variant="primary" icon={<Plus aria-hidden />} onClick={() => setDialog(true)}>{t('ctr.authority.create')}</Button>} />
      <FilterBar className="mb-3" resultCount={q.data?.length ?? null}>
        <Select label={t('ctr.statusLabel')} hideLabel className="w-48" value={status} onChange={(e) => setStatus(e.target.value)} placeholder={t('ctr.all')}
          options={AUTHORITY_STATUSES.map((s) => ({ value: s, label: t(`ctr.status.${s}`) }))} />
      </FilterBar>
      <div className="overflow-hidden rounded-lg border border-line bg-surface shadow-card">
        <DataTable caption={t('ctr.authority.list')} columns={columns} rows={q.data ?? []} rowKey={(a) => a.id} loading={q.isPending}
          error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('ctr.authority.empty')} className="[&_td]:align-top" />
      </div>
      {dialog && <AuthorityDialog onClose={() => setDialog(false)} />}
    </>
  );
}

function AuthorityActions({ a, canManage }: { a: SigningAuthority; canManage: boolean }) {
  const { t } = useTranslation();
  const askReason = useReasonPrompt();
  const me = useAuthStore((s) => s.me)?.userId ?? null;
  const m = useSigningAuthorityAction();
  const canApprove = canManage && a.status === 'PENDING_APPROVAL' && me !== a.createdBy && me !== a.userId;
  const canRevoke = canManage && a.status !== 'REVOKED';
  if (!canApprove && !canRevoke) return null;
  return (
    <div className="flex flex-col items-end gap-2">
      <span className="flex flex-wrap justify-end gap-2">
        {canApprove && <Button size="sm" variant="primary" loading={m.isPending} onClick={() => m.mutate({ id: a.id, action: 'approve' })}>{t('ctr.authority.approve')}</Button>}
        {canRevoke && (
          <Button size="sm" loading={m.isPending} onClick={async () => {
            const reason = await askReason({ title: t('ctr.authority.revoke'), label: t('ctr.authority.revokeReason'), message: t('ctr.reasonMin'),
              confirmLabel: t('ctr.authority.revoke'), tone: 'danger', maxLength: 500 });
            if (reason) m.mutate({ id: a.id, action: 'revoke', reason });
          }}>{t('ctr.authority.revoke')}</Button>
        )}
      </span>
      {m.isError && <ErrorState error={m.error} />}
    </div>
  );
}

function AuthorityDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const le = useWorkingLegalEntity();
  const toast = useToast();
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
            authorizationDocNo: f.docNo.trim(), documentId: doc.id, validFrom: f.from, validTo: f.to || undefined }, {
            onSuccess: () => { toast.show({ tone: 'success', title: t('ctr.authority.saved') }); onClose(); },
          });
        } catch (err) {
          setUploadError(err);
        }
      }}>
        {!le && <p className="text-sm text-warning-fg">{t('ctr.chooseLegalEntity')}</p>}
        <UserPicker label={t('pickers.label.authorizedUser')} value={f.userId ? Number(f.userId) : null} onChange={(v) => setF({ ...f, userId: v === null ? '' : String(v) })} required />
        <Select label={t('ctr.authority.scope')} value={f.scope} onChange={set('scope')} options={SIGNING_SCOPES.map((s) => ({ value: s, label: t(`ctr.scope.${s}`) }))} />
        <Input label={t('ctr.authority.maxAmount')} inputMode="numeric" numeric suffix="₫" value={f.maxAmount}
          hint={f.maxAmount ? formatVnd(Number(f.maxAmount)) : undefined}
          onChange={(e) => setF({ ...f, maxAmount: e.target.value.replace(/[^\d]/g, '') })} />
        <Input label={t('ctr.authority.docNo')} value={f.docNo} onChange={set('docNo')} maxLength={100} required />
        <div className="grid gap-3 sm:grid-cols-2">
          <DatePicker label={t('ctr.template.effectiveFrom')} value={f.from} onChange={(v) => setF({ ...f, from: v })} required />
          <DatePicker label={t('ctr.template.effectiveTo')} value={f.to} onChange={(v) => setF({ ...f, to: v })} />
        </div>
        <FileInput label={t('ctr.authority.file')} onChange={setFile} />
        <p className="text-caption text-ink-muted">{t('ctr.authority.hint')}</p>
        {uploadError !== null && <ErrorState error={uploadError} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={invalid}>{t('ctr.authority.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
