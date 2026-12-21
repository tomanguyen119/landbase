import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, DatePicker, Dialog, EmptyState, ErrorState, Loading, Select, Textarea, useToast } from '../../../design-system';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { FormulaPriceNote } from '../../../domain-ui/FormulaPriceNote';
import { GenerateDocumentButton } from '../../../domain-ui/GeneratedDocuments';
import {
  CONSENT_CHANNELS, type PaymentMethodChange, type PmcPreview, type PmcSide, awaitingSignature, useApprovedPlans, useCreatePaymentMethodChange,
  usePaymentMethodChangePreview, usePaymentMethodChangeSignPreview, usePaymentMethodChanges, useSignPaymentMethodChange, useWithdrawPaymentMethodChange,
  type PmcCapCheck, type PmcOverdueInstallment,
} from '../api';
import { canChangePaymentMethod, pairInstallments } from '../logic';
import { useReasonPrompt } from '../components/useReasonPrompt';
import { CtrStatus } from './shared';
import { useRuleNames } from '../../../domain-ui/serverText';

/**
 * ADR-090: "Đổi phương thức thanh toán" of a deal – the server recomputes (same calculator and policies, same price basis), shows before / after,
 * and a person other than the requester approves from the approval inbox (workflow PAYMENT_METHOD_CHANGE). Nothing is computed here.
 * ADR-092: the new price may come from the method's price formula (shown with its steps); after signing the approved amendment is printed,
 * signed by the customer and applies from the signing date recorded here (BQ-192) – until then the old schedule stays in force.
 */
export function PaymentMethodChangeCard({ transactionId, projectId, isActive, status }: { transactionId: number; projectId?: number; isActive: boolean;
  status?: string }) {
  const { t } = useTranslation();
  const canRequest = useCan('ctr.paymentmethod.change.request');
  const canViewContract = useCan('ctr.contract.view');
  const canApprove = useCan('ctr.paymentmethod.change.approve');
  const canSign = useCan('ctr.contract.sign.record');
  const canSee = canViewContract || canRequest || canApprove;
  const list = usePaymentMethodChanges(transactionId, canSee);
  const [dialog, setDialog] = useState(false);
  if (!canSee) return null;
  const pending = (list.data ?? []).some((x) => x.status === 'PENDING_APPROVAL' || awaitingSignature(x));
  return (
    <Card className="mt-4" title={t('paymentMethodChange.title')}
      actions={canRequest && projectId !== undefined && canChangePaymentMethod(status, isActive, pending)
        && <Button size="sm" variant="primary" onClick={() => setDialog(true)}>{t('paymentMethodChange.action')}</Button>}>
      {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? (
        <EmptyState>{t('paymentMethodChange.empty')}</EmptyState>
      ) : (
        <ul className="flex flex-col gap-2 text-sm">{list.data.map((x) => <ChangeRow key={x.id} x={x} canWithdraw={canRequest} canSign={canSign} />)}</ul>
      )}
      {dialog && projectId !== undefined && <ChangeDialog transactionId={transactionId} projectId={projectId} onClose={() => setDialog(false)} />}
    </Card>
  );
}

function ChangeRow({ x, canWithdraw, canSign }: { x: PaymentMethodChange; canWithdraw: boolean; canSign: boolean }) {
  const { t } = useTranslation();
  const askReason = useReasonPrompt();
  const withdraw = useWithdrawPaymentMethodChange();
  const sign = useSignPaymentMethodChange();
  const [signing, setSigning] = useState(false);
  const unsigned = awaitingSignature(x);
  return (
    <li className="rounded-md border border-line p-3">
      <div className="flex flex-wrap items-center gap-2">
        <span className="num font-medium text-ink">{x.changeNo}</span>
        <CtrStatus status={x.status} t={t} />
        <span>{t(`paymentMethodChange.phase.${x.phase}`)}</span>
        <span>{x.preview.from.planName} → {x.preview.to.planName}</span>
        <span className="num text-ink-muted">{formatDateTime(x.submittedAt)}</span>
        {x.effectiveDate && <span>{t('paymentMethodChange.effectiveDate')}: <span className="num">{formatDate(x.effectiveDate)}</span></span>}
        {unsigned && <Badge tone="warning">{t('paymentMethodChange.awaitingSignature')}</Badge>}
        {(x.status === 'APPROVED' || x.status === 'SIGNED') && x.phase === 'AFTER_SIGNING'
          && <GenerateDocumentButton documentType="PAYMENT_METHOD_AMENDMENT" recordId={x.id} />}
        {unsigned && canSign && <Button size="sm" variant="primary" onClick={() => setSigning(true)}>{t('paymentMethodChange.recordSigned')}</Button>}
        {(x.status === 'PENDING_APPROVAL' || unsigned) && canWithdraw && (
          <Button size="sm" loading={withdraw.isPending} onClick={async () => {
            const action = t(unsigned ? 'paymentMethodChange.cancelUnsigned' : 'paymentMethodChange.withdraw');
            const reason = await askReason({ title: action, label: t(unsigned ? 'paymentMethodChange.cancelUnsignedReason' : 'paymentMethodChange.withdrawReason'),
              message: t('ctr.reasonMin'), confirmLabel: action, tone: 'danger', maxLength: 1000 });
            if (reason) withdraw.mutate({ id: x.id, rowVersion: x.rowVersion, reason });
          }}>{t(unsigned ? 'paymentMethodChange.cancelUnsigned' : 'paymentMethodChange.withdraw')}</Button>
        )}
      </div>
      {x.formulaCode && (
        <FormulaPriceNote code={x.formulaCode} versionNo={x.formulaVersionNo} snapshotId={x.formulaSnapshotId ?? null}
          trace={x.preview.reprice?.formulaTrace ?? null} />
      )}
      <p className="mt-1 text-caption text-ink-muted">{x.reason}{x.closeReason ? ` · ${x.closeReason}` : ''}</p>
      {withdraw.isError && <ErrorState error={withdraw.error} />}
      {signing && <SignDialog x={x} pending={sign.isPending} error={sign.error}
        onClose={() => { setSigning(false); sign.reset(); }}
        onOk={(signedDate) => sign.mutate({ id: x.id, rowVersion: x.rowVersion, signedDate }, { onSuccess: () => setSigning(false) })} />}
    </li>
  );
}

/** BQ-192: the signing date written on the amendment – not in the future, not before the contract was signed, at most the tenant's limit in the
 *  past (ADR-094 BQ-200, default 30 days); all checked by the server. "Kiểm tra" asks the server what signing on that date does: installments
 *  overdue at once, and the re-split of the remainder when money arrived after the approval (BQ-201, no new approval while the price is unchanged). */
function SignDialog({ x, pending, error, onClose, onOk }: { x: PaymentMethodChange; pending: boolean; error: unknown; onClose: () => void;
  onOk: (signedDate: string) => void }) {
  const { t } = useTranslation();
  const [date, setDate] = useState('');
  const check = usePaymentMethodChangeSignPreview();
  const checked = check.data && check.data.signedDate === date ? check.data : null;
  return (
    <Dialog open title={t('paymentMethodChange.recordSignedTitle', { no: x.changeNo })} onClose={onClose}>
      <div className="flex flex-col gap-3">
        <p className="text-sm text-ink-muted">{t('paymentMethodChange.recordSignedHint')}</p>
        <DatePicker label={t('paymentMethodChange.signedDate')} value={date} onChange={setDate} />
        {check.isError && <ErrorState error={check.error} />}
        {checked && (
          <div className="flex flex-col gap-1 rounded-md border border-line p-3 text-caption">
            {checked.rescheduled && <p className="text-warning-fg">{t('paymentMethodChange.rescheduledOnSign')}</p>}
            <OverdueList items={checked.overdueAtOnce} />
            {checked.warnings.map((w) => <p key={w} className="text-warning-fg">{w}</p>)}
            {checked.preview.legalCaps && <LegalCaps caps={checked.preview.legalCaps} />}
          </div>
        )}
        {error != null && <ErrorState error={error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button onClick={onClose}>{t('app.cancel')}</Button>
          <Button disabled={!date} loading={check.isPending} onClick={() => check.mutate({ id: x.id, signedDate: date })}>
            {t('paymentMethodChange.signCheck')}</Button>
          <Button variant="primary" disabled={!date} loading={pending} onClick={() => onOk(date)}>{t('paymentMethodChange.recordSigned')}</Button>
        </div>
      </div>
    </Dialog>
  );
}

/** ADR-094 (BQ-200): installments already due on the signing date. */
function OverdueList({ items }: { items: PmcOverdueInstallment[] | null | undefined }) {
  const { t } = useTranslation();
  if (!items || items.length === 0) return null;
  return (
    <div>
      <p className="font-semibold text-warning-fg">{t('paymentMethodChange.overdueAtOnce')}</p>
      <ul className="list-disc pl-4">
        {items.map((o) => <li key={o.seqNo}>{t('paymentMethodChange.overdueLine', { seq: o.seqNo, name: o.name, due: formatDate(o.dueDate),
          amount: formatVnd(o.amountDue), days: o.daysOverdue, grace: o.graceDays })}</li>)}
      </ul>
    </div>
  );
}

/** ADR-094 (BQ-187 / BQ-197): the legal ceilings on the new price – stage, % reached, ceiling, legal reference. */
function LegalCaps({ caps }: { caps: PmcCapCheck }) {
  const { t } = useTranslation();
  const ruleNames = useRuleNames();
  return (
    <div className="text-caption">
      <p className="font-semibold">{t('paymentMethodChange.legalCaps.title', { rule: ruleNames[caps.ruleCode] ?? caps.ruleCode, no: caps.ruleVersionNo })}
        {caps.foreignInvestedSeller && ` · ${t('paymentMethodChange.legalCaps.foreign')}`}</p>
      <table className="w-full">
        <tbody>
          {caps.limits.map((l) => (
            <tr key={l.code} className="border-t border-line">
              <td>{t(`paymentMethodChange.legalCaps.${l.code}`)}</td>
              <td className="num whitespace-nowrap py-0.5 text-right">{formatVnd(l.amount)}</td>
              <td className={l.passed ? 'num whitespace-nowrap py-0.5 text-right' : 'num whitespace-nowrap py-0.5 text-right font-medium text-danger-fg'}>{l.pct.toLocaleString('vi-VN')}% / {l.maxPct.toLocaleString('vi-VN')}%</td>
            </tr>
          ))}
        </tbody>
      </table>
      {caps.legalReference && <p className="text-ink-muted">{t('paymentMethodChange.legalCaps.reference', { ref: caps.legalReference })}</p>}
    </div>
  );
}

function ChangeDialog({ transactionId, projectId, onClose }: { transactionId: number; projectId: number; onClose: () => void }) {
  const { t } = useTranslation();
  const plans = useApprovedPlans(projectId);
  const toast = useToast();
  const preview = usePaymentMethodChangePreview();
  const create = useCreatePaymentMethodChange();
  const [planId, setPlanId] = useState<number | null>(null);
  const [reason, setReason] = useState('');
  const [consent, setConsent] = useState<string>('IN_PERSON');
  const p = preview.data;
  return (
    <Dialog open size="lg" title={t('paymentMethodChange.action')} onClose={onClose}>
      <div className="flex flex-col gap-3">
        <Select label={t('paymentMethodChange.toPlan')} value={planId ?? ''} onChange={(e) => { setPlanId(Number(e.target.value) || null); preview.reset(); }}
          placeholder={t('paymentMethodChange.pickPlan')} options={(plans.data ?? []).map((x) => ({ value: String(x.id), label: `${x.planCode} – ${x.planName} (v${x.versionNo})` }))} />
        <Button className="self-start" disabled={!planId} loading={preview.isPending} onClick={() => planId && preview.mutate({ transactionId, toPlanId: planId })}>
          {t('paymentMethodChange.preview')}
        </Button>
        {preview.isError && <ErrorState error={preview.error} />}
        {p && <Comparison p={p} />}
        {p && (
          <>
            <Textarea label={t('paymentMethodChange.reason')} rows={2} value={reason} onChange={(e) => setReason(e.target.value)} required hint={t('ctr.reasonMin')} />
            <Select label={t('paymentMethodChange.consentChannel')} value={consent} onChange={(e) => setConsent(e.target.value)}
              options={CONSENT_CHANNELS.map((c) => ({ value: c, label: t(`paymentMethodChange.consent.${c}`) }))} />
          </>
        )}
        {create.isError && <ErrorState error={create.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" disabled={!p || !planId || reason.trim().length < 5} loading={create.isPending}
            onClick={() => planId && create.mutate({ transactionId, toPlanId: planId, reason: reason.trim(), consentChannel: consent }, {
              onSuccess: () => { toast.show({ tone: 'success', title: t('paymentMethodChange.submitted') }); onClose(); },
            })}>
            {t('paymentMethodChange.submit')}
          </Button>
        </div>
      </div>
    </Dialog>
  );
}

/** Before / after: totals, then the installments side by side (money already on an installment stays where it is). */
function Comparison({ p }: { p: PmcPreview }) {
  const { t } = useTranslation();
  const side = (s: PmcSide) => (
    <dl className="grid grid-cols-2 gap-x-2 gap-y-0.5 text-caption">
      <dt className="text-ink-muted">{t('paymentMethodChange.method')}</dt><dd className="text-right">{s.planName}</dd>
      <dt className="text-ink-muted">{t('sal.price.net')}</dt><dd className="num whitespace-nowrap text-right">{formatVnd(s.netPriceExVat)}</dd>
      <dt className="text-ink-muted">{t('sal.price.vat')}</dt><dd className="num whitespace-nowrap text-right">{formatVnd(s.vatAmount)}</dd>
      <dt className="border-t border-line pt-0.5 font-semibold">{t('sal.price.total')}</dt>
      <dd className="num whitespace-nowrap border-t border-line pt-0.5 text-right font-semibold">{formatVnd(s.totalPrice)}</dd>
    </dl>
  );
  return (
    <div className="flex flex-col gap-3 rounded-md border border-line p-3">
      <p className="text-sm">
        {t(`paymentMethodChange.phase.${p.phase}`)} · {t('paymentMethodChange.paidAmount')}: <span className="num">{formatVnd(p.paidAmount)}</span>
        {p.requiresDiscountApproval && ` · ${t('paymentMethodChange.discountApproval', { role: p.approverRole ?? '' })}`}
      </p>
      <div className="grid gap-3 sm:grid-cols-2">
        <div className="rounded-md bg-surface-2 p-2"><p className="mb-1 text-caption font-semibold">{t('paymentMethodChange.before')}</p>{side(p.from)}</div>
        <div className="rounded-md bg-primary-soft/60 p-2"><p className="mb-1 text-caption font-semibold">{t('paymentMethodChange.after')}</p>{side(p.to)}</div>
      </div>
      <div className="overflow-x-auto scrollbar-thin">
      <table className="w-full text-caption">
        <caption className="sr-only">{t('paymentMethodChange.compareCaption')}</caption>
        <thead><tr className="text-left text-ink-muted">
          <th scope="col" className="py-1 pr-2 font-medium">{t('paymentMethodChange.before')}</th><th scope="col" className="py-1 pr-2 text-right font-medium">{t('paymentMethodChange.amount')}</th>
          <th scope="col" className="py-1 pr-2 font-medium">{t('paymentMethodChange.after')}</th><th scope="col" className="py-1 text-right font-medium">{t('paymentMethodChange.amount')}</th>
        </tr></thead>
        <tbody>
          {pairInstallments(p.from.installments, p.to.installments).map(([a, b], i) => (
            <tr key={i} className="border-t border-line align-top">
              <td className="py-1 pr-2">{a ? `${a.seqNo}. ${a.name}` : ''}{a?.dueTermText ? <span className="block text-ink-muted">{a.dueTermText}</span> : null}</td>
              <td className="num whitespace-nowrap py-1 pr-2 text-right">{a ? formatVnd(a.amountDue) : ''}{a && a.amountPaid > 0 ? <span className="block text-success">{t('paymentMethodChange.paid')} {formatVnd(a.amountPaid)}</span> : null}</td>
              <td className="py-1 pr-2">{b ? `${b.seqNo}. ${b.name}` : ''}{b?.dueDate ? <span className="num block text-ink-muted">{formatDate(b.dueDate)}</span> : b?.dueTermText ? <span className="block text-ink-muted">{b.dueTermText}</span> : null}</td>
              <td className="num whitespace-nowrap py-1 text-right">{b ? formatVnd(b.amountDue) : ''}{b && b.amountPaid > 0 ? <span className="block text-success">{t('paymentMethodChange.paid')} {formatVnd(b.amountPaid)}</span> : null}</td>
            </tr>
          ))}
        </tbody>
      </table>
      </div>
      {p.reprice && (
        <div className="text-caption">
          <p className="font-semibold">{t('paymentMethodChange.reprice.title')}</p>
          {p.reprice.formulaCode
            ? <FormulaPriceNote code={p.reprice.formulaCode} versionNo={p.reprice.formulaVersionNo} trace={p.reprice.formulaTrace ?? null} />
            : <p className="text-ink-muted">{t('paymentMethodChange.reprice.default')}</p>}
          <table className="w-full">
            <tbody>
              {p.reprice.priceLines.filter((l) => l.before !== 0 || l.after !== 0).map((l) => (
                <tr key={l.code} className="border-t border-line">
                  <td className="py-0.5">{l.label}</td><td className="num whitespace-nowrap py-0.5 text-right">{formatVnd(l.before)}</td>
                  <td className="num whitespace-nowrap py-0.5 text-right">{formatVnd(l.after)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <p className="text-ink-muted">{p.reprice.explanation}</p>
        </div>
      )}
      {p.legalCaps && <LegalCaps caps={p.legalCaps} />}
      <div className="text-caption"><OverdueList items={p.overdueAtOnce} /></div>
      {p.warnings.map((w) => <p key={w} className="text-caption text-warning-fg">{w}</p>)}
    </div>
  );
}
