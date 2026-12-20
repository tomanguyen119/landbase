import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading } from '../../../design-system';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate, formatVnd } from '../../../platform/format';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useCan } from '../../../platform/permissions/useCan';
import { businessToday, inputCls } from './shared';
import {
  PAYEE_TYPES, PAYMENT_METHODS, type AccountingEvent, type StatementWithTax, downloadCsv, missingParameters, useAccountingSync, useDeferred, useMarkPaidWithMethod,
  usePayeeProfile, usePitRegister, useRecognised, useRecordInvoice, useSavePayeeProfile, useTaxParameters, validatePayeeProfile,
} from '../commission/tax';
import { DateField } from '../../../design-system/DateInput';

const useWorkingLe = () => useAuthStore((s) => s.me?.workingLegalEntityIds?.[0]);
const warnCls = 'rounded border border-warning bg-warning-soft p-2 text-sm text-warning';

/** "Chưa cấu hình thuế": which commission tax parameters have no approved version today (ADR-080). Never shows a default value. */
export function TaxParamBanner() {
  const { t } = useTranslation();
  const le = useWorkingLe();
  const q = useTaxParameters(le);
  if (!q.data) return null;
  const missing = missingParameters(q.data);
  if (missing.length === 0) return <p className="mb-3 text-xs text-ink-muted">{t('commission.tax.allConfigured')}</p>;
  return (
    <div className={`${warnCls} mb-3`} role="status">
      <span className="font-medium">{t('commission.tax.notConfigured')}</span>{' '}
      {missing.map((c) => t(`commission.tax.rule.${c}`)).join(' · ')}
      <span className="block text-xs">{t('commission.tax.notConfiguredHint')}</span>
    </div>
  );
}

/** Invoice (DOANH_NGHIEP), PIT withholding (CA_NHAN), HROnline export (NHAN_VIEN), payment and accounting events of a statement. */
export function StatementTaxBlock({ s }: { s: StatementWithTax }) {
  const { t } = useTranslation();
  const manage = useCan('agy.commission.statement.manage');
  // ADR-095 (BQ-173): only payment accounting records the payment (not the statement's author / submitter / approver – the server checks)
  const markPaid = useCan('agy.commission.statement.markpaid');
  const tax = s.tax;
  const invoice = useRecordInvoice();
  const paid = useMarkPaidWithMethod();
  const [inv, setInv] = useState({ invoiceNo: tax?.invoiceNo ?? '', invoiceSeries: tax?.invoiceSeries ?? '', invoiceDate: tax?.invoiceDate ?? businessToday(),
    lookupCode: tax?.invoiceLookupCode ?? '', amountExVat: String(tax?.invoiceAmountExVat ?? s.totalAmount), vatAmount: tax?.invoiceVatAmount?.toString() ?? '' });
  const [pay, setPay] = useState({ paymentReference: '', paidDate: businessToday(), paymentMethod: 'BANK_TRANSFER' });
  const [exportErr, setExportErr] = useState<unknown>(null);
  if (!tax) return null;
  const payee = tax.payeeType ?? tax.partnerPayeeType;
  const open = s.status === 'SUBMITTED' || s.status === 'APPROVED';
  return (
    <div className="flex flex-col gap-2 rounded border border-line p-2 text-sm">
      <div className="flex flex-wrap items-center gap-3">
        <h3 className="font-medium">{t('commission.tax.title')}</h3>
        <span>{t('commission.tax.payee')}: {payee ? t(`commission.tax.payeeType.${payee}`) : t('commission.tax.payeeMissing')}</span>
      </div>
      {tax.missingParameters.length > 0 && (
        <div className={warnCls}>{t('commission.tax.notConfigured')} {tax.missingParameters.map((c) => t(`commission.tax.rule.${c}`)).join(' · ')}</div>
      )}

      {payee === 'DOANH_NGHIEP' && (
        <div className="flex flex-col gap-1">
          <h4 className="font-medium">{t('commission.tax.invoice')}</h4>
          {tax.invoiceNo ? (
            <dl className="grid grid-cols-3 gap-x-3 gap-y-1">
              <dt className="text-ink-muted">{t('commission.tax.invoiceNo')}</dt><dd className="col-span-2">{tax.invoiceSeries} – {tax.invoiceNo} ({formatDate(tax.invoiceDate)})</dd>
              <dt className="text-ink-muted">{t('commission.tax.lookupCode')}</dt><dd className="col-span-2">{tax.invoiceLookupCode ?? '–'}</dd>
              <dt className="text-ink-muted">{t('commission.tax.amountExVat')}</dt><dd className="col-span-2">{formatVnd(tax.invoiceAmountExVat ?? 0)}</dd>
              <dt className="text-ink-muted">{t('commission.tax.vatAmount')}</dt>
              <dd className="col-span-2">{formatVnd(tax.invoiceVatAmount ?? 0)} <span className="text-ink-muted">({t('commission.tax.expectedVat')}: {formatVnd(tax.expectedVatAmount ?? 0)})</span></dd>
            </dl>
          ) : <p className="text-ink-muted">{t('commission.tax.noInvoice')}</p>}
          {tax.invoiceWarnings.map((w) => <div key={w} className={warnCls}>{t(`commission.tax.warning.${w}`)}</div>)}
          {manage && open && (
            <form className="grid grid-cols-3 items-end gap-2" onSubmit={(e) => {
              e.preventDefault();
              invoice.mutate({ id: s.id, rowVersion: s.rowVersion, invoiceNo: inv.invoiceNo, invoiceSeries: inv.invoiceSeries, invoiceDate: inv.invoiceDate,
                lookupCode: inv.lookupCode || undefined, amountExVat: Number(inv.amountExVat), vatAmount: Number(inv.vatAmount) });
            }}>
              <Field label={t('commission.tax.invoiceSeries')} required maxLength={20} value={inv.invoiceSeries} onChange={(e) => setInv({ ...inv, invoiceSeries: e.target.value })} />
              <Field label={t('commission.tax.invoiceNo')} required maxLength={20} value={inv.invoiceNo} onChange={(e) => setInv({ ...inv, invoiceNo: e.target.value })} />
              <DateField label={t('commission.tax.invoiceDate')} required max={businessToday()} value={inv.invoiceDate}
                onChange={(e) => setInv({ ...inv, invoiceDate: e.target.value })} />
              <Field label={t('commission.tax.lookupCode')} maxLength={100} value={inv.lookupCode} onChange={(e) => setInv({ ...inv, lookupCode: e.target.value })} />
              <Field label={t('commission.tax.amountExVat')} type="number" step={1} required value={inv.amountExVat} onChange={(e) => setInv({ ...inv, amountExVat: e.target.value })} />
              <Field label={t('commission.tax.vatAmount')} type="number" step={1} required value={inv.vatAmount} onChange={(e) => setInv({ ...inv, vatAmount: e.target.value })} />
              <p className="col-span-2 text-xs text-ink-muted">{t('commission.tax.invoiceHint')}</p>
              <Button type="submit" loading={invoice.isPending}>{t('commission.tax.recordInvoice')}</Button>
            </form>
          )}
          {invoice.isError && <ErrorState error={invoice.error} />}
        </div>
      )}

      {payee === 'CA_NHAN' && (
        <div className="flex flex-col gap-1">
          <h4 className="font-medium">{t('commission.tax.pit')}</h4>
          {tax.pitWithheld === null ? <p className="text-ink-muted">{t('commission.tax.pitAtSubmit')}</p> : (
            <dl className="grid grid-cols-3 gap-x-3 gap-y-1">
              <dt className="text-ink-muted">{t('commission.tax.pitBase')}</dt><dd className="col-span-2">{formatVnd(tax.pitBase ?? 0)}</dd>
              {tax.pitRatePct !== null && <><dt className="text-ink-muted">{t('commission.tax.pitRate')}</dt>
                <dd className="col-span-2">{tax.pitRatePct}% · {t('commission.tax.threshold')} {formatVnd(tax.pitThreshold ?? 0)}</dd></>}
              <dt className="text-ink-muted">{t('commission.tax.pitWithheld')}</dt>
              <dd className="col-span-2 font-medium">{formatVnd(tax.pitWithheld)}{tax.pitExemptReason && ` – ${t(`commission.tax.exempt.${tax.pitExemptReason}`)}`}</dd>
              {s.status !== 'PAID' && <dd className="col-span-3 text-xs text-ink-muted">{t('commission.tax.pitEstimateHint')}</dd>}
              {s.status === 'PAID' && tax.pitEstimated != null && tax.pitEstimated !== tax.pitWithheld && (
                <dd className="col-span-3 text-xs text-ink-muted">{t('commission.tax.pitEstimated', { amount: formatVnd(tax.pitEstimated) })}</dd>
              )}
            </dl>
          )}
          {tax.pitSplitWarning && <div className={warnCls}>{t('commission.tax.pitSplitWarning')}</div>}
        </div>
      )}

      {payee === 'NHAN_VIEN' && (
        <div className="flex flex-col gap-1">
          <p className="text-ink-muted">{t('commission.tax.employeeHint')}</p>
          {manage && s.status === 'APPROVED' && (
            <Button onClick={() => { setExportErr(null); downloadCsv(`/agy/commission/statements/${s.id}/export-hronline`, {}, `hronline-${s.statementNo}.csv`)
              .catch(setExportErr); }}>{t('commission.tax.exportHr')}</Button>
          )}
          {tax.exportedAt && <p className="text-xs text-ink-muted">{t('commission.tax.exportedAt')}: {formatDate(tax.exportedAt)}</p>}
          {exportErr !== null && <ErrorState error={exportErr} />}
        </div>
      )}

      <div className="flex flex-wrap gap-4">
        <span>{t('commission.tax.netPayable')}: <span className="font-semibold">{formatVnd(tax.netPayable)}</span></span>
        {tax.paymentMethod && <span>{t(`commission.tax.method.${tax.paymentMethod}`)}</span>}
      </div>
      {tax.cashOverThreshold && <div className={warnCls}>{t('commission.tax.cashFlag')}</div>}
      {s.status === 'APPROVED' && tax.paymentBlockers.length > 0 && (
        <div className={warnCls}>{tax.paymentBlockers.map((b) => t(`errors.${b}`)).join(' ')}</div>
      )}
      {markPaid && s.status === 'APPROVED' && payee !== 'NHAN_VIEN' && (
        <form className="grid grid-cols-4 items-end gap-2" onSubmit={(e) => {
          e.preventDefault();
          paid.mutate({ id: s.id, rowVersion: s.rowVersion, ...pay });
        }}>
          <Field label={t('commission.statement.paidRef')} required value={pay.paymentReference} onChange={(e) => setPay({ ...pay, paymentReference: e.target.value })} />
          <DateField label={t('commission.statement.paidDate')} required max={businessToday()} value={pay.paidDate}
            onChange={(e) => setPay({ ...pay, paidDate: e.target.value })} />
          <label className="flex flex-col gap-1"><span className="font-medium">{t('commission.tax.paymentMethod')}</span>
            <select className={inputCls} value={pay.paymentMethod} onChange={(e) => setPay({ ...pay, paymentMethod: e.target.value })}>
              {PAYMENT_METHODS.map((m) => <option key={m} value={m}>{t(`commission.tax.method.${m}`)}</option>)}
            </select>
          </label>
          <Button type="submit" variant="primary" loading={paid.isPending} disabled={tax.paymentBlockers.length > 0}>{t('commission.statement.markPaid')}</Button>
          <p className="col-span-4 text-xs text-ink-muted">{t('commission.statement.paidHint')}</p>
        </form>
      )}
      {paid.isError && <ErrorState error={paid.error} />}

      <div className="flex flex-col gap-1">
        <h4 className="font-medium">{t('commission.tax.accounting')}</h4>
        {tax.accountingStatus && <p className="text-ink-muted">{t(`commission.tax.accountingStatus.${tax.accountingStatus}`)}</p>}
        {tax.accountingEvents.length > 0 && <EventTable events={tax.accountingEvents} />}
      </div>
    </div>
  );
}

function EventTable({ events }: { events: AccountingEvent[] }) {
  const { t } = useTranslation();
  return (
    <table className="w-full text-sm">
      <thead><tr className="text-left text-ink-muted">
        <th>{t('commission.tax.event')}</th><th>{t('commission.tax.variant')}</th><th>{t('commission.lines.deal')}</th><th>{t('commission.tax.date')}</th>
        <th className="text-right">{t('commission.amount')}</th><th>{t('commission.tax.posting')}</th>
      </tr></thead>
      <tbody>
        {events.map((e) => (
          <tr key={e.id} className="border-t border-line">
            <td>{t(`commission.tax.source.${e.sourceType}`)}</td><td className="font-mono text-xs">{e.variant}</td><td>{e.transactionNo ?? '–'}</td>
            <td>{formatDate(e.eventDate)}</td><td className="text-right">{formatVnd(e.amount)}</td>
            <td>{t(`commission.tax.postingStatus.${e.postingStatus}`)}{e.entryNo ? ` (${e.entryNo})` : ''}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Reports (ADR-080): PIT withholding register, deferred commission per unit, recognised commission – each exportable as CSV. */
export function ReportsTab() {
  const { t } = useTranslation();
  const le = useWorkingLe();
  const manage = useCan('agy.commission.statement.manage');
  const today = businessToday();
  const [range, setRange] = useState({ from: `${today.slice(0, 8)}01`, to: today });
  const pit = usePitRegister({ legalEntityId: le, ...range });
  const deferred = useDeferred({ legalEntityId: le, asOf: range.to });
  const rec = useRecognised({ legalEntityId: le, ...range });
  const sync = useAccountingSync();
  const [err, setErr] = useState<unknown>(null);
  const exp = (report: string) => { setErr(null); downloadCsv(`/agy/commission/reports/${report}/export`, { legalEntityId: le, ...range }, `hoa-hong-${report}.csv`).catch(setErr); };
  return (
    <div className="flex flex-col gap-4">
      <Card title={t('commission.tax.reports')} actions={manage && le && (
        <Button loading={sync.isPending} onClick={() => sync.mutate({ legalEntityId: le })}>{t('commission.tax.sync')}</Button>)}>
        <div className="flex flex-wrap items-end gap-3">
          <DateField label={t('commission.lines.from')} value={range.from} onChange={(e) => setRange({ ...range, from: e.target.value })} />
          <DateField label={t('commission.lines.to')} value={range.to} onChange={(e) => setRange({ ...range, to: e.target.value })} />
        </div>
        <p className="mt-2 text-xs text-ink-muted">{t('commission.tax.reportsHint')}</p>
        {sync.data && <p className="mt-2 text-sm">{t('commission.tax.syncDone', { created: sync.data.created, recognised: sync.data.recognised })}
          {sync.data.pending.map((p) => ` · ${p.statementNo}: ${t(`commission.tax.accountingStatus.${p.reason}`)}`).join('')}</p>}
        {(sync.isError || err !== null) && <ErrorState error={sync.error ?? err} />}
      </Card>
      <Card title={t('commission.tax.pitRegister')} actions={<Button onClick={() => exp('pit')}>{t('commission.tax.exportCsv')}</Button>}>
        {pit.isPending ? <Loading /> : pit.isError ? <ErrorState error={pit.error} /> : pit.data.length === 0 ? <EmptyState>{t('commission.tax.empty')}</EmptyState> : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted">
              <th>{t('commission.tax.paidDate')}</th><th>{t('commission.statement.no')}</th><th>{t('commission.partner')}</th><th className="text-right">{t('commission.tax.pitBase')}</th>
              <th className="text-right">{t('commission.tax.pitWithheld')}</th><th>{t('commission.tax.reason')}</th><th className="text-right">{t('commission.tax.netPaid')}</th>
            </tr></thead>
            <tbody>
              {pit.data.map((r) => (
                <tr key={r.statementId} className="border-t border-line">
                  <td>{formatDate(r.paidDate)}</td><td className="font-mono">{r.statementNo}</td><td>{r.partnerName} ({r.taxCode})</td>
                  <td className="text-right">{formatVnd(r.pitBase)}</td><td className="text-right">{formatVnd(r.pitWithheld)}</td>
                  <td>{r.pitExemptReason ? t(`commission.tax.exempt.${r.pitExemptReason}`) : `${r.pitRatePct ?? ''}%`}</td><td className="text-right">{formatVnd(r.netPaid)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </Card>
      <Card title={t('commission.tax.deferred')} actions={<Button onClick={() => exp('deferred')}>{t('commission.tax.exportCsv')}</Button>}>
        {deferred.isPending ? <Loading /> : deferred.isError ? <ErrorState error={deferred.error} /> : deferred.data.length === 0 ? <EmptyState>{t('commission.tax.empty')}</EmptyState> : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted">
              <th>{t('commission.lines.deal')}</th><th className="text-right">{t('commission.tax.deferredAmt')}</th><th className="text-right">{t('commission.tax.reversedAmt')}</th>
              <th className="text-right">{t('commission.tax.recognisedAmt')}</th><th className="text-right">{t('commission.tax.balance')}</th>
            </tr></thead>
            <tbody>
              {deferred.data.map((r, i) => (
                <tr key={r.transactionId ?? `u${i}`} className="border-t border-line">
                  <td>{r.transactionNo ?? t('commission.tax.unallocated')}</td><td className="text-right">{formatVnd(r.deferred)}</td>
                  <td className="text-right">{formatVnd(r.reversed)}</td><td className="text-right">{formatVnd(r.recognised)}</td>
                  <td className="text-right font-medium">{formatVnd(r.balance)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </Card>
      <Card title={t('commission.tax.recognised')} actions={<Button onClick={() => exp('recognised')}>{t('commission.tax.exportCsv')}</Button>}>
        {rec.isPending ? <Loading /> : rec.isError ? <ErrorState error={rec.error} /> : rec.data.length === 0 ? <EmptyState>{t('commission.tax.empty')}</EmptyState> : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted">
              <th>{t('commission.tax.date')}</th><th>{t('commission.lines.deal')}</th><th>{t('commission.tax.reason')}</th><th className="text-right">{t('commission.amount')}</th>
            </tr></thead>
            <tbody>
              {rec.data.map((r) => (
                <tr key={r.id} className="border-t border-line">
                  <td>{formatDate(r.eventDate)}</td><td>{r.transactionNo ?? '–'}</td><td>{t(`commission.tax.recognition.${r.variant}`)}</td>
                  <td className="text-right">{formatVnd(r.amount)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </Card>
    </div>
  );
}

/** Payee tax profile of a partner: personal identifiers are uploaded as PII documents, never typed into a field (ADR-080). */
export function PayeeProfileDialog({ partnerId, onClose }: { partnerId: number; onClose: () => void }) {
  const { t } = useTranslation();
  const manage = useCan('agy.partner.manage');
  const q = usePayeeProfile(partnerId);
  const save = useSavePayeeProfile();
  const [v, setV] = useState<{ payeeType: string; employeeCode: string; identityDocumentId?: number; pitCommitmentDocumentId?: number;
    pitCommitmentYear: string; ack: boolean } | null>(null);
  const [uploadErr, setUploadErr] = useState<unknown>(null);
  const p = q.data;
  const form = v ?? (p ? { payeeType: p.payeeType ?? 'DOANH_NGHIEP', employeeCode: p.employeeCode ?? '', identityDocumentId: p.identityDocumentId ?? undefined,
    pitCommitmentDocumentId: p.pitCommitmentDocumentId ?? undefined, pitCommitmentYear: p.pitCommitmentYear?.toString() ?? '', ack: false } : null);
  const upload = async (file: File | undefined, field: 'identityDocumentId' | 'pitCommitmentDocumentId') => {
    if (!file || !form) return;
    setUploadErr(null);
    try {
      const d = await uploadDocument(file, { title: field === 'identityDocumentId' ? t('commission.tax.identityDoc') : t('commission.tax.commitmentDoc'),
        category: 'OTHER', confidentiality: 'PII' });
      setV({ ...form, [field]: d.id });
    } catch (e) { setUploadErr(e); }
  };
  const input = form && {
    payeeType: form.payeeType, employeeCode: form.payeeType === 'NHAN_VIEN' ? form.employeeCode : undefined,
    identityDocumentId: form.payeeType === 'CA_NHAN' ? form.identityDocumentId : undefined,
    pitCommitmentDocumentId: form.payeeType === 'CA_NHAN' ? form.pitCommitmentDocumentId : undefined,
    pitCommitmentYear: form.payeeType === 'CA_NHAN' && form.pitCommitmentYear ? Number(form.pitCommitmentYear) : undefined,
    acknowledgeLegalWarning: form.payeeType === 'CA_NHAN' ? form.ack : undefined,
  };
  const errs = input ? validatePayeeProfile(input) : [];
  return (
    <Dialog open title={t('commission.tax.profileTitle')} onClose={onClose}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : p && form && input && (
        <form className="flex flex-col gap-3 text-sm" onSubmit={(e) => {
          e.preventDefault();
          save.mutate({ partnerId, body: { ...input, rowVersion: p.rowVersion } }, { onSuccess: () => setV(null) });
        }}>
          <p>{p.partnerCode} – {p.partnerName} · {t('commission.tax.taxCode')} {p.taxCode}</p>
          <label className="flex flex-col gap-1"><span className="font-medium">{t('commission.tax.payee')}</span>
            <select className={inputCls} disabled={!manage} value={form.payeeType} onChange={(e) => setV({ ...form, payeeType: e.target.value })}>
              {PAYEE_TYPES.map((x) => <option key={x} value={x}>{t(`commission.tax.payeeType.${x}`)}</option>)}
            </select>
          </label>
          <p className="text-xs text-ink-muted">{t(`commission.tax.payeeHint.${form.payeeType}`)}</p>
          {form.payeeType === 'NHAN_VIEN' && (
            <Field label={t('commission.tax.employeeCode')} required disabled={!manage} value={form.employeeCode} onChange={(e) => setV({ ...form, employeeCode: e.target.value })} />
          )}
          {form.payeeType === 'CA_NHAN' && (
            <>
              <div className={warnCls}>{t('commission.tax.individualWarning')}</div>
              <label className="flex items-center gap-2"><input type="checkbox" disabled={!manage} checked={form.ack} onChange={(e) => setV({ ...form, ack: e.target.checked })} />
                {t('commission.tax.acknowledge')}</label>
              <label className="flex flex-col gap-1"><span className="font-medium">{t('commission.tax.identityDoc')}</span>
                <span className="text-xs text-ink-muted">{form.identityDocumentId ? `#${form.identityDocumentId}` : t('commission.tax.noDoc')} · {t('commission.tax.piiHint')}</span>
                {manage && <input type="file" accept=".pdf,.jpg,.jpeg,.png" onChange={(e) => void upload(e.target.files?.[0], 'identityDocumentId')} />}
              </label>
              <label className="flex flex-col gap-1"><span className="font-medium">{t('commission.tax.commitmentDoc')}</span>
                <span className="text-xs text-ink-muted">{form.pitCommitmentDocumentId ? `#${form.pitCommitmentDocumentId}` : t('commission.tax.noDoc')}</span>
                {manage && <input type="file" accept=".pdf,.jpg,.jpeg,.png" onChange={(e) => void upload(e.target.files?.[0], 'pitCommitmentDocumentId')} />}
              </label>
              <Field label={t('commission.tax.commitmentYear')} type="number" min={2000} max={2100} disabled={!manage} value={form.pitCommitmentYear}
                onChange={(e) => setV({ ...form, pitCommitmentYear: e.target.value })} />
            </>
          )}
          {manage && errs.length > 0 && <ul className="text-xs text-warning">{errs.map((x) => <li key={x}>{t(x)}</li>)}</ul>}
          {(save.isError || uploadErr !== null) && <ErrorState error={save.error ?? uploadErr} />}
          {save.isSuccess && <p className="text-success">{t('commission.tax.saved')}</p>}
          <div className="flex justify-end gap-2">
            <Button type="button" onClick={onClose}>{t('app.close')}</Button>
            {manage && <Button type="submit" variant="primary" loading={save.isPending} disabled={errs.length > 0}>{t('commission.save')}</Button>}
          </div>
        </form>
      )}
    </Dialog>
  );
}
