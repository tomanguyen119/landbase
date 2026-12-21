import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Button, Card, Dialog, ErrorState, Field, KeyFigures, Loading, PageHeader, Timeline, type TimelineItem } from '../../../design-system';
import { useUserNames } from '../../../domain-ui/UserPicker';
import { useAuthStore } from '../../../platform/auth/authStore';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { type Contract, type ContractStep, useContract, useContractStep } from '../api';
import { contractActions, legalNoteRequired } from '../logic';
import { ChecksTable, CtrStatus, FileInput, businessToday, inputCls } from './shared';
import { ApprovalTrail } from '../../../domain-ui/ApprovalTrail';
import { CustomFieldsSection } from '../../../domain-ui/CustomFieldsSection';
import { GeneratedDocumentsCard } from '../../../domain-ui/GeneratedDocuments';
import { PaymentMethodSummary } from '../../../domain-ui/PaymentMethodSummary';
import { PaymentMethodChangeCard } from './PaymentMethodChange';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { DateField } from '../../../design-system/DateInput';

/**
 * A sale contract (ADR-020): values from the accepted quotation, versions (file + hashed data snapshot), the latest checks, and the steps the
 * current user may take. Approval happens in the approval inbox (workflow SALE_CONTRACT); AI never approves or signs.
 */
export function ContractDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useContract(id);
  const me = useAuthStore((s) => s.me);
  const perms = {
    create: useCan('ctr.contract.create'), check: useCan('ctr.contract.check'), legalReview: useCan('ctr.contract.legalreview'),
    signRecord: useCan('ctr.contract.sign.record'), signVerify: useCan('ctr.contract.sign.verify'),
  };
  const step = useContractStep();
  const d = q.data;
  const names = useUserNames(d ? [d.createdBy, d.legalReviewedBy, d.approvedBy, d.signedRecordedBy, d.signedVerifiedBy] : []);
  const [dialog, setDialog] = useState<'version' | 'review' | 'record' | 'cancel' | null>(null);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const c = q.data;
  const actions = contractActions(c, me?.userId ?? null, perms);
  const run = (s: ContractStep) => step.mutate({ id: c.id, rowVersion: c.rowVersion, step: s });
  const current = c.versions.find((v) => v.versionNo === c.currentVersionNo);
  const who = (id: number | null | undefined) => (id ? names.data?.[id] ?? `#${id}` : '—');
  // in time order (stable, so steps recorded at the same moment keep their lifecycle order); the cancellation, which has no time here, last
  const dated: (TimelineItem & { at?: string | null })[] = [
    { key: 'created', at: c.createdAt, title: t('ctr.trail.created'), meta: `${who(c.createdBy)} · ${formatDateTime(c.createdAt)}` },
    ...(c.legalReviewedAt ? [{ key: 'legal', at: c.legalReviewedAt, title: t('ctr.trail.legal'), meta: `${who(c.legalReviewedBy)} · ${formatDateTime(c.legalReviewedAt)}`,
      note: c.legalReviewNote ?? undefined }] : []),
    ...(c.approvedAt ? [{ key: 'approved', at: c.approvedAt, title: `${t('ctr.trail.approved')} (v${c.approvedVersionNo})`, meta: `${who(c.approvedBy)} · ${formatDateTime(c.approvedAt)}`,
      tone: 'success' as const }] : []),
    ...(c.signedRecordedAt ? [{ key: 'recorded', at: c.signedRecordedAt, title: t('ctr.trail.recorded'), meta: `${who(c.signedRecordedBy)} · ${formatDateTime(c.signedRecordedAt)}` }] : []),
    ...(c.signedVerifiedAt ? [{ key: 'verified', at: c.signedVerifiedAt, title: t('ctr.trail.verified'), meta: `${who(c.signedVerifiedBy)} · ${formatDateTime(c.signedVerifiedAt)}`,
      tone: 'success' as const }] : []),
  ];
  const time = (x: { at?: string | null }) => (x.at ? new Date(x.at).getTime() : Number.MAX_SAFE_INTEGER);
  const trail: TimelineItem[] = [
    ...dated.map((x, i) => ({ x, i })).sort((a, b) => time(a.x) - time(b.x) || a.i - b.i).map(({ x: { at: _at, ...item } }) => item),
    ...(c.cancelReason ? [{ key: 'cancelled', title: t('ctr.trail.cancelled'), note: c.cancelReason, tone: 'danger' as const }] : []),
  ];
  return (
    <>
      <PageHeader title={`${t('ctr.contract.title')} ${c.contractNo}`} back={{ to: '/app/contracts', label: t('ctr.contract.list') }}
        actions={
          <span className="flex flex-wrap gap-2">
            {actions.includes('runChecks') && <Button loading={step.isPending} onClick={() => run({ kind: 'checks/run', body: { submitForReview: false } })}>{t('ctr.action.runChecks')}</Button>}
            {actions.includes('submitReview') && (
              <Button variant="primary" loading={step.isPending} onClick={() => run({ kind: 'checks/run', body: { submitForReview: true } })}>{t('ctr.action.submitReview')}</Button>
            )}
            {actions.includes('newVersion') && <Button onClick={() => setDialog('version')}>{t('ctr.action.newVersion')}</Button>}
            {actions.includes('legalReview') && <Button variant="primary" onClick={() => setDialog('review')}>{t('ctr.action.legalReview')}</Button>}
            {actions.includes('recordSigned') && <Button onClick={() => setDialog('record')}>{t('ctr.action.recordSigned')}</Button>}
            {actions.includes('verifySigned') && (
              <Button variant="primary" loading={step.isPending}
                onClick={() => { if (window.confirm(t('ctr.action.verifyAsk'))) run({ kind: 'verify-signed', body: {} }); }}>{t('ctr.action.verifySigned')}</Button>
            )}
            {actions.includes('cancel') && <Button onClick={() => setDialog('cancel')}>{t('ctr.action.cancel')}</Button>}
          </span>
        }>
        <span className="flex flex-wrap items-center gap-2 text-sm">
          <CtrStatus status={c.status} t={t} />
          {t(`ctr.kind.${c.contractKind}`)} · {t('ctr.contract.transaction')}{' '}
          <Link className="text-link underline-offset-2 hover:underline" to={`/app/transactions/${c.transactionId}`}>{c.transactionNo}</Link>
        </span>
      </PageHeader>
      <KeyFigures items={[
        { label: t('ctr.contract.valueIncVat'), value: formatVnd(c.contractValueIncVat), emphasis: true },
        { label: t('ctr.contract.valueExVat'), value: formatVnd(c.contractValueExVat) },
        { label: c.signedDate ? t('ctr.contract.signedDate') : t('ctr.contract.expectedSignDate'), value: formatDate(c.signedDate ?? c.expectedSignDate) },
        { label: t('ctr.version.list'), value: `v${c.currentVersionNo}`, hint: current ? formatDateTime(current.createdAt) : undefined },
      ]} />
      <AiContextActions entity={{ type: 'ctr.Contract', id, label: c.contractNo }} />
      {step.isError && <div className="mb-3"><ErrorState error={step.error} /></div>}
      {c.status === 'PENDING_APPROVAL' && <p className="mb-3 text-sm text-ink-muted">{t('ctr.contract.pendingHint')}</p>}
      <div className="grid gap-4 lg:grid-cols-2">
        <Card title={t('ctr.contract.values')}>
          <dl className="grid grid-cols-2 gap-x-4 gap-y-2 text-sm">
            <dt className="text-ink-muted">{t('ctr.contract.valueExVat')}</dt><dd className="text-right">{formatVnd(c.contractValueExVat)}</dd>
            <dt className="text-ink-muted">{t('ctr.contract.landValue')}</dt><dd className="text-right">{formatVnd(c.landValueDeductible)}</dd>
            <dt className="text-ink-muted">{t('ctr.contract.vat')}</dt><dd className="text-right">{formatVnd(c.vatAmount)}</dd>
            <dt className="font-medium">{t('ctr.contract.valueIncVat')}</dt><dd className="text-right font-medium">{formatVnd(c.contractValueIncVat)}</dd>
            <dt className="text-ink-muted">{t('ctr.contract.maintenanceFee')}</dt><dd className="text-right">{formatVnd(c.maintenanceFee)}</dd>
            <dt className="text-ink-muted">{t('ctr.contract.expectedSignDate')}</dt><dd className="text-right">{formatDate(c.expectedSignDate)}</dd>
            {c.signedDate && <><dt className="text-ink-muted">{t('ctr.contract.signedDate')}</dt><dd className="text-right">{formatDate(c.signedDate)}</dd></>}
            {c.effectiveDate && <><dt className="text-ink-muted">{t('ctr.contract.effectiveDate')}</dt><dd className="text-right">{formatDate(c.effectiveDate)}</dd></>}
          </dl>
          <p className="mt-2 text-xs text-ink-muted">{t('ctr.contract.valuesHint')}</p>
          {c.paymentMethod && (
            <div className="mt-3 border-t border-line pt-2">
              <PaymentMethodSummary methodName={c.paymentMethod.planName} penalty={c.paymentMethod.penalty} />
            </div>
          )}
        </Card>
        <Card title={t('ctr.contract.trail')}>
          <Timeline items={trail} />
        </Card>
      </div>
      <Card className="mt-4" title={t('ctr.check.title')}><ChecksTable checks={c.latestChecks} /></Card>
      {current && (
        <Card className="mt-4" title={t('ctr.version.schedule', { version: current.versionNo })}>
          <table className="w-full text-sm">
            <thead className="text-left text-ink-muted">
              <tr>
                <th className="px-3 py-1 font-medium">{t('ctr.version.installment')}</th>
                <th className="px-3 py-1 font-medium">{t('ctr.version.dueDate')}</th>
                <th className="px-3 py-1 text-right font-medium">{t('ctr.version.amountDue')}</th>
              </tr>
            </thead>
            <tbody>
              {current.snapshot.schedule.map((i) => (
                <tr key={i.seqNo} className="border-t border-line">
                  <td className="px-3 py-1">{i.seqNo}. {i.lineName}{i.coveredByDeposit && <span className="ml-1 text-xs text-ink-muted">({t('ctr.version.covered')})</span>}</td>
                  <td className="px-3 py-1">{i.dueDate ? formatDate(i.dueDate) : (i.dueTermText ?? t(`ctr.trigger.${i.triggerType}`, { defaultValue: i.triggerType }))}</td>
                  <td className="px-3 py-1 text-right">{formatVnd(i.amountDue)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <p className="mt-2 text-xs text-ink-muted">{t('ctr.version.depositNote', { amount: formatVnd(current.snapshot.depositsPaid) })}</p>
        </Card>
      )}
      <Card className="mt-4" title={t('ctr.version.list')}>
        <ul className="text-sm">
          {c.versions.map((v) => (
            <li key={v.versionNo} className="border-t border-line py-1 first:border-t-0">
              v{v.versionNo}{v.versionKind === 'PAYMENT_METHOD_AMENDMENT' && ` · ${t('paymentMethodChange.amendmentVersion')}`} · {formatDateTime(v.createdAt)} · {t('ctr.version.file')} #{v.documentId} (v{v.documentVersionNo}) · {v.snapshot.templateCode} v
              {v.snapshot.templateVersionNo}{v.changeNote && ` · ${v.changeNote}`}
              <div className="break-all font-mono text-xs text-ink-muted" title="SHA-256">{v.contentSha256}</div>
            </li>
          ))}
        </ul>
      </Card>
      <PaymentMethodChangeCard transactionId={c.transactionId} projectId={c.projectId} isActive={c.status !== 'CANCELLED'}
        status={c.status === 'SIGNED' ? 'CONTRACT_SIGNED' : c.status === 'CANCELLED' ? undefined : 'CONTRACT_DRAFTING'} />
      <CustomFieldsSection entityType="CONTRACT" entityId={c.id} className="mt-4" />
      <GeneratedDocumentsCard documentType="SALE_CONTRACT" recordId={c.id} className="mt-4" />
      {dialog === 'version' && <VersionDialog c={c} onClose={() => setDialog(null)} />}
      {dialog === 'review' && <ReviewDialog c={c} onClose={() => setDialog(null)} />}
      {dialog === 'record' && <RecordDialog c={c} onClose={() => setDialog(null)} />}
      {dialog === 'cancel' && <CancelDialog c={c} onClose={() => setDialog(null)} />}
      <div className="mt-4"><ApprovalTrail documentType="SALE_CONTRACT" documentId={id} /></div>
    </>
  );
}

function useStepDialog(c: Contract, onClose: () => void) {
  const m = useContractStep();
  return { m, send: (s: ContractStep) => m.mutate({ id: c.id, rowVersion: c.rowVersion, step: s }, { onSuccess: onClose }) };
}

function VersionDialog({ c, onClose }: { c: Contract; onClose: () => void }) {
  const { t } = useTranslation();
  const { m, send } = useStepDialog(c, onClose);
  const [file, setFile] = useState<File | null>(null);
  const [date, setDate] = useState(c.expectedSignDate);
  const [note, setNote] = useState('');
  const [uploadError, setUploadError] = useState<unknown>(null);
  return (
    <Dialog open title={t('ctr.action.newVersion')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={async (e) => {
        e.preventDefault();
        setUploadError(null);
        let documentId: number | undefined;
        try {
          if (file) documentId = (await uploadDocument(file, { title: `${c.contractNo} v${c.currentVersionNo + 1}`, category: 'CONTRACT', confidentiality: 'INTERNAL' })).id;
        } catch (err) {
          setUploadError(err);
          return;
        }
        send({ kind: 'versions', body: { documentId, expectedSignDate: date, changeNote: note.trim() } });
      }}>
        <FileInput label={t('ctr.contract.file')} onChange={setFile} />
        <DateField label={t('ctr.contract.expectedSignDate')} min={businessToday()} value={date} onChange={(e) => setDate(e.target.value)} required />
        <Field label={t('ctr.version.changeNote')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} required />
        {uploadError !== null && <ErrorState error={uploadError} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!note.trim()}>{t('ctr.action.newVersion')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function ReviewDialog({ c, onClose }: { c: Contract; onClose: () => void }) {
  const { t } = useTranslation();
  const { m, send } = useStepDialog(c, onClose);
  const [decision, setDecision] = useState<'APPROVE' | 'REQUEST_CHANGES'>('APPROVE');
  const [note, setNote] = useState('');
  const needNote = legalNoteRequired(c.latestChecks, decision);
  return (
    <Dialog open title={t('ctr.action.legalReview')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); send({ kind: 'legal-review', body: { decision, note: note.trim() || undefined } }); }}>
        <select aria-label={t('ctr.review.decision')} className={inputCls} value={decision}
          onChange={(e) => setDecision(e.target.value as 'APPROVE' | 'REQUEST_CHANGES')}>
          <option value="APPROVE">{t('ctr.review.APPROVE')}</option>
          <option value="REQUEST_CHANGES">{t('ctr.review.REQUEST_CHANGES')}</option>
        </select>
        <Field label={t('ctr.review.note')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={2000} required={needNote} />
        <p className="text-xs text-ink-muted">{t('ctr.review.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={needNote && !note.trim()}>{t('ctr.review.send')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function RecordDialog({ c, onClose }: { c: Contract; onClose: () => void }) {
  const { t } = useTranslation();
  const { m, send } = useStepDialog(c, onClose);
  const [date, setDate] = useState(businessToday());
  const [file, setFile] = useState<File | null>(null);
  const [uploadError, setUploadError] = useState<unknown>(null);
  return (
    <Dialog open title={t('ctr.action.recordSigned')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={async (e) => {
        e.preventDefault();
        if (!file) return;
        setUploadError(null);
        try {
          const doc = await uploadDocument(file, { title: `${c.contractNo} – ${t('ctr.contract.signedCopy')}`, category: 'CONTRACT', confidentiality: 'INTERNAL' });
          send({ kind: 'record-signed', body: { signedDate: date, signedDocumentId: doc.id } });
        } catch (err) {
          setUploadError(err);
        }
      }}>
        <DateField label={t('ctr.contract.signedDate')} max={businessToday()} value={date} onChange={(e) => setDate(e.target.value)} required />
        <FileInput label={t('ctr.contract.signedCopy')} onChange={setFile} />
        <p className="text-xs text-ink-muted">{t('ctr.record.hint')}</p>
        {uploadError !== null && <ErrorState error={uploadError} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!file}>{t('ctr.action.recordSigned')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function CancelDialog({ c, onClose }: { c: Contract; onClose: () => void }) {
  const { t } = useTranslation();
  const { m, send } = useStepDialog(c, onClose);
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t('ctr.action.cancel')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); send({ kind: 'cancel', body: { reason: reason.trim() } }); }}>
        <Field label={t('ctr.cancel.reason')} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={1000} required />
        <p className="text-xs text-ink-muted">{t('ctr.cancel.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={reason.trim().length < 5}>{t('ctr.action.cancel')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
