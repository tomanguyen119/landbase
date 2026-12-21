import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import {
  Button, Card, DataTable, DatePicker, Dialog, ErrorState, Input, KeyFigures, Loading, PageHeader, Select, Timeline, useConfirm, useToast,
  type DataColumn, type TimelineItem,
} from '../../../design-system';
import { useUserNames } from '../../../domain-ui/UserPicker';
import type { TFunction } from 'i18next';
import { useAuthStore } from '../../../platform/auth/authStore';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { type Contract, type ContractStep, type ContractVersion, useContract, useContractStep } from '../api';
import { contractActions, legalNoteRequired } from '../logic';
import { ChecksTable, CtrStatus, FileInput, businessToday } from './shared';
import { ApprovalTrail } from '../../../domain-ui/ApprovalTrail';
import { CustomFieldsSection } from '../../../domain-ui/CustomFieldsSection';
import { GeneratedDocumentsCard } from '../../../domain-ui/GeneratedDocuments';
import { PaymentMethodSummary } from '../../../domain-ui/PaymentMethodSummary';
import { PaymentMethodChangeCard } from './PaymentMethodChange';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { ProcessStatusFlow } from '../../../domain-ui/processes/components/ProcessStatusFlow';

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
  const { confirm } = useConfirm();
  const d = q.data;
  const names = useUserNames(d ? [d.createdBy, d.legalReviewedBy, d.approvedBy, d.signedRecordedBy, d.signedVerifiedBy] : []);
  const [dialog, setDialog] = useState<'version' | 'review' | 'record' | 'cancel' | null>(null);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const c = q.data;
  const actions = contractActions(c, me?.userId ?? null, perms);
  const run = (s: ContractStep) => step.mutate({ id: c.id, rowVersion: c.rowVersion, step: s });
  const current = c.versions.find((v) => v.versionNo === c.currentVersionNo);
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
                onClick={async () => {
                  if (await confirm({ title: t('ctr.action.verifyAsk'), confirmLabel: t('ctr.action.verifySigned') })) run({ kind: 'verify-signed', body: {} });
                }}>{t('ctr.action.verifySigned')}</Button>
            )}
            {actions.includes('cancel') && <Button onClick={() => setDialog('cancel')}>{t('ctr.action.cancel')}</Button>}
          </span>
        }>
        <span className="flex flex-wrap items-center gap-2 text-sm">
          <CtrStatus status={c.status} t={t} />
          {t(`ctr.kind.${c.contractKind}`)} · {t('ctr.contract.transaction')}{' '}
          <Link className="num text-link underline-offset-2 hover:underline" to={`/app/transactions/${c.transactionId}`}>{c.transactionNo}</Link>
        </span>
      </PageHeader>
      <KeyFigures items={[
        { label: t('ctr.contract.valueIncVat'), value: formatVnd(c.contractValueIncVat), emphasis: true },
        { label: t('ctr.contract.valueExVat'), value: formatVnd(c.contractValueExVat) },
        { label: c.signedDate ? t('ctr.contract.signedDate') : t('ctr.contract.expectedSignDate'), value: formatDate(c.signedDate ?? c.expectedSignDate) },
        { label: t('ctr.version.list'), value: `v${c.currentVersionNo}`, hint: current ? formatDateTime(current.createdAt) : undefined },
      ]} />
      <ProcessStatusFlow className="mb-4" processId="transaction.contract" status={{ entity: 'ctr.Contract', value: c.status }} />
      <AiContextActions entity={{ type: 'ctr.Contract', id, label: c.contractNo }} />
      {step.isError && <div className="mb-3"><ErrorState error={step.error} /></div>}
      {c.status === 'PENDING_APPROVAL' && <p className="mb-3 rounded-md border border-line bg-warning-soft px-3 py-2 text-sm text-warning-fg">{t('ctr.contract.pendingHint')}</p>}
      <div className="grid gap-4 lg:grid-cols-2">
        <Card title={t('ctr.contract.values')}>
          <dl className="grid grid-cols-2 gap-x-3 gap-y-1 text-sm [&_dd]:num [&_dd]:whitespace-nowrap [&_dd]:text-right [&_dd]:text-ink">
            <dt className="text-ink-muted">{t('ctr.contract.valueExVat')}</dt><dd>{formatVnd(c.contractValueExVat)}</dd>
            <dt className="text-ink-muted">{t('ctr.contract.landValue')}</dt><dd>{formatVnd(c.landValueDeductible)}</dd>
            <dt className="text-ink-muted">{t('ctr.contract.vat')}</dt><dd>{formatVnd(c.vatAmount)}</dd>
            <dt className="border-t border-line pt-1 font-semibold text-ink">{t('ctr.contract.valueIncVat')}</dt>
            <dd className="border-t border-line pt-1 font-semibold">{formatVnd(c.contractValueIncVat)}</dd>
            <dt className="text-ink-muted">{t('ctr.contract.maintenanceFee')}</dt><dd>{formatVnd(c.maintenanceFee)}</dd>
            <dt className="text-ink-muted">{t('ctr.contract.expectedSignDate')}</dt><dd>{formatDate(c.expectedSignDate)}</dd>
            {c.signedDate && <><dt className="text-ink-muted">{t('ctr.contract.signedDate')}</dt><dd>{formatDate(c.signedDate)}</dd></>}
            {c.effectiveDate && <><dt className="text-ink-muted">{t('ctr.contract.effectiveDate')}</dt><dd>{formatDate(c.effectiveDate)}</dd></>}
          </dl>
          <p className="mt-2 text-caption text-ink-muted">{t('ctr.contract.valuesHint')}</p>
          {c.paymentMethod && (
            <div className="mt-3 border-t border-line pt-2">
              <PaymentMethodSummary methodName={c.paymentMethod.planName} penalty={c.paymentMethod.penalty} />
            </div>
          )}
        </Card>
        <Card title={t('ctr.contract.trail')}>
          <Timeline label={t('ctr.contract.trail')} items={trailItems(c, t, names.data)} />
        </Card>
      </div>
      <Card className="mt-4" title={t('ctr.check.title')}><ChecksTable checks={c.latestChecks} /></Card>
      {current && <ScheduleCard version={current} />}
      <Card className="mt-4" title={t('ctr.version.list')}>
        <ul className="flex flex-col divide-y divide-line text-sm">
          {c.versions.map((v) => (
            <li key={v.versionNo} className="py-2 first:pt-0 last:pb-0">
              <span className="num font-medium text-ink">v{v.versionNo}</span>
              {v.versionKind === 'PAYMENT_METHOD_AMENDMENT' && ` · ${t('paymentMethodChange.amendmentVersion')}`} · <span className="num">{formatDateTime(v.createdAt)}</span> · {t('ctr.version.file')} #{v.documentId} (v{v.documentVersionNo}) · {v.snapshot.templateCode} v
              {v.snapshot.templateVersionNo}{v.changeNote && ` · ${v.changeNote}`}
              <div className="break-all font-mono text-caption text-ink-muted" title="SHA-256">{v.contentSha256}</div>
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

/**
 * The contract trail: who (name from the user directory, else the user id) and when, exactly as stored on the contract; the legal note on its
 * step and the cancel reason as stored. In time order (stable, so steps recorded at the same moment keep their lifecycle order); the
 * cancellation, which has no time here, last.
 */
function trailItems(c: Contract, t: TFunction, names?: Record<number, string>): TimelineItem[] {
  const who = (id: number | null) => (id ? names?.[id] ?? `#${id}` : '—');
  const step = (key: string, label: string, by: number | null, at: string, extra?: Partial<TimelineItem>): TimelineItem & { at: string } => ({
    key, at, title: label, meta: <span>{who(by)} · <time className="num" dateTime={at}>{formatDateTime(at)}</time></span>, ...extra,
  });
  const dated: (TimelineItem & { at: string })[] = [step('created', t('ctr.trail.created'), c.createdBy, c.createdAt)];
  if (c.legalReviewedAt) dated.push(step('legal', t('ctr.trail.legal'), c.legalReviewedBy, c.legalReviewedAt, { note: c.legalReviewNote ?? undefined }));
  if (c.approvedAt) dated.push(step('approved', `${t('ctr.trail.approved')} (v${c.approvedVersionNo})`, c.approvedBy, c.approvedAt, { tone: 'success' }));
  if (c.signedRecordedAt) dated.push(step('recorded', t('ctr.trail.recorded'), c.signedRecordedBy, c.signedRecordedAt));
  if (c.signedVerifiedAt) dated.push(step('verified', t('ctr.trail.verified'), c.signedVerifiedBy, c.signedVerifiedAt, { tone: 'success' }));
  const out: TimelineItem[] = dated.map((x, i) => ({ x, i })).sort((a, b) => new Date(a.x.at).getTime() - new Date(b.x.at).getTime() || a.i - b.i)
    .map(({ x: { at: _at, ...item } }) => item);
  // a legal note without a review time (not expected) still shows, as in the stored record
  if (c.legalReviewNote && !c.legalReviewedAt) out.push({ key: 'legalNote', title: <span className="font-normal text-ink-muted">{t('ctr.trail.note')}: {c.legalReviewNote}</span>, tone: 'neutral' });
  if (c.cancelReason) out.push({ key: 'cancelled', title: t('ctr.trail.cancelled'), note: c.cancelReason, tone: 'danger' });
  return out;
}

type ScheduleLine = ContractVersion['snapshot']['schedule'][number];

/** The payment schedule frozen in the current version's data snapshot (nothing recomputed here). */
function ScheduleCard({ version }: { version: ContractVersion }) {
  const { t } = useTranslation();
  const columns: DataColumn<ScheduleLine>[] = [
    { key: 'installment', header: t('ctr.version.installment'), cell: (i) => (
      <>{i.seqNo}. {i.lineName}{i.coveredByDeposit && <span className="ml-1 text-caption text-ink-muted">({t('ctr.version.covered')})</span>}</>
    ) },
    { key: 'dueDate', header: t('ctr.version.dueDate'), numeric: true,
      cell: (i) => (i.dueDate ? formatDate(i.dueDate) : (i.dueTermText ?? t(`ctr.trigger.${i.triggerType}`, { defaultValue: i.triggerType }))) },
    { key: 'amountDue', header: t('ctr.version.amountDue'), numeric: true, cell: (i) => formatVnd(i.amountDue) },
  ];
  return (
    <Card className="mt-4" padding="none" title={t('ctr.version.schedule', { version: version.versionNo })}
      footer={<p className="mr-auto text-caption text-ink-muted">{t('ctr.version.depositNote', { amount: formatVnd(version.snapshot.depositsPaid) })}</p>}>
      <DataTable caption={t('ctr.version.schedule', { version: version.versionNo })} columns={columns} rows={version.snapshot.schedule}
        rowKey={(i) => i.seqNo} density="compact" />
    </Card>
  );
}

function useStepDialog(c: Contract, onClose: () => void) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useContractStep();
  return { m, send: (s: ContractStep) => m.mutate({ id: c.id, rowVersion: c.rowVersion, step: s }, {
    onSuccess: () => { toast.show({ tone: 'success', title: t('ctr.contract.stepDone', { no: c.contractNo }) }); onClose(); },
  }) };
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
        <DatePicker label={t('ctr.contract.expectedSignDate')} min={businessToday()} value={date} onChange={setDate} required />
        <Input label={t('ctr.version.changeNote')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} required />
        {uploadError !== null && <ErrorState error={uploadError} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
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
        <Select label={t('ctr.review.decision')} value={decision} onChange={(e) => setDecision(e.target.value as 'APPROVE' | 'REQUEST_CHANGES')}
          options={[{ value: 'APPROVE', label: t('ctr.review.APPROVE') }, { value: 'REQUEST_CHANGES', label: t('ctr.review.REQUEST_CHANGES') }]} />
        <Input label={t('ctr.review.note')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={2000} required={needNote} />
        <p className="text-caption text-ink-muted">{t('ctr.review.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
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
        <DatePicker label={t('ctr.contract.signedDate')} max={businessToday()} value={date} onChange={setDate} required />
        <FileInput label={t('ctr.contract.signedCopy')} onChange={setFile} />
        <p className="text-caption text-ink-muted">{t('ctr.record.hint')}</p>
        {uploadError !== null && <ErrorState error={uploadError} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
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
        <Input label={t('ctr.cancel.reason')} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={1000} required />
        <p className="text-caption text-ink-muted">{t('ctr.cancel.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={reason.trim().length < 5}>{t('ctr.action.cancel')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
