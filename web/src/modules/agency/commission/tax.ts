import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuthStore } from '../../../platform/auth/authStore';
import { API_BASE, http, refreshAccessToken } from '../../../platform/http/client';
import { HttpError, type ApiEnvelope } from '../../../platform/http/errors';
import { useLegalEntityStore } from '../../../platform/legal-entity/legalEntityStore';
import type { Statement } from '../../../domain-ui/CommissionLines';

/**
 * Commission tax & accounting mechanism (ADR-080, BQ-24). Rates, thresholds and the cost-recognition method are business rules approved by the chief
 * accountant – the web never assumes a value. Accounting events become journal drafts only through accountant-declared posting rules; nothing is posted here.
 */
export const PAYEE_TYPES = ['DOANH_NGHIEP', 'CA_NHAN', 'NHAN_VIEN'] as const;
export const PAYMENT_METHODS = ['BANK_TRANSFER', 'CASH'] as const;
export const TAX_RULES = ['COMMISSION_VAT_EXPECTED_RATE', 'COMMISSION_PIT_WITHHOLD_RATE', 'COMMISSION_PIT_WITHHOLD_THRESHOLD', 'PAYMENT_NON_CASH_THRESHOLD',
  'COMMISSION_COST_RECOGNITION'] as const;

export type TaxParameter = { ruleCode: string; name: string; configured: boolean; versionId: number | null; versionNo: number | null;
  effectiveFrom: string | null; effectiveTo: string | null; valueJson: string | null; legalReference: string | null };
export type AccountingEvent = { id: number; sourceType: string; variant: string; sourceNo: string; statementId: number | null; partnerId: number;
  transactionId: number | null; transactionNo: string | null; projectId: number | null; eventDate: string; amount: number; costMethod: string;
  description: string; postingStatus: 'NO_POSTING_RULE' | 'READY' | 'DRAFTED' | 'POSTED'; entryNo: string | null; entryStatus: string | null };
export type StatementTax = {
  payeeType: string | null; partnerPayeeType: string | null; invoiceNo: string | null; invoiceSeries: string | null; invoiceDate: string | null;
  invoiceLookupCode: string | null; invoiceAmountExVat: number | null; invoiceVatAmount: number | null; expectedVatAmount: number | null;
  invoiceWarnings: string[]; pitBase: number | null; pitRatePct: number | null; pitThreshold: number | null; pitWithheld: number | null;
  pitExemptReason: string | null; netPayable: number; paymentMethod: string | null; netPaid: number | null; cashOverThreshold: boolean;
  /** ADR-095 (BQ-177): PIT computed at submission (estimate); the final one is fixed at the payment date. Split-payment warning. */
  pitEstimated?: number | null; pitSplitWarning?: boolean;
  exportedAt: string | null; missingParameters: string[]; paymentBlockers: string[]; accountingStatus: string | null; accountingEvents: AccountingEvent[];
};
export type StatementWithTax = Statement & { tax?: StatementTax | null };
export type PayeeProfile = { partnerId: number; partnerCode: string; partnerName: string; taxCode: string; payeeType: string | null;
  employeeCode: string | null; identityDocumentId: number | null; pitCommitmentDocumentId: number | null; pitCommitmentYear: number | null;
  updatedBy: number | null; updatedAt: string | null; legalWarning: string | null; rowVersion: string };
export type PayeeProfileInput = { payeeType: string; employeeCode?: string; identityDocumentId?: number; pitCommitmentDocumentId?: number;
  pitCommitmentYear?: number; acknowledgeLegalWarning?: boolean };
export type PitRow = { statementId: number; statementNo: string; partnerCode: string; partnerName: string; taxCode: string; periodFrom: string; periodTo: string;
  paidDate: string; pitBase: number; pitRatePct: number | null; pitThreshold: number | null; pitWithheld: number; pitExemptReason: string | null;
  netPaid: number; paymentReference: string };
export type DeferredRow = { transactionId: number | null; transactionNo: string | null; projectId: number | null; propertyId: number | null; kind: string;
  deferred: number; reversed: number; recognised: number; balance: number; lastEventDate: string };
export type RecognisedRow = { id: number; eventDate: string; period: string; variant: string; transactionId: number | null; transactionNo: string | null;
  projectId: number | null; propertyId: number | null; amount: number; sourceNo: string };
export type SyncResult = { statements: number; created: number; recognised: number; pending: { statementId: number; statementNo: string; reason: string }[] };

const useLe = () => useLegalEntityStore((s) => s.current);
const base = '/agy/commission';

export function useTaxParameters(legalEntityId: number | undefined) {
  const le = useLe();
  return useQuery({ queryKey: ['agy-commission', 'tax-parameters', le, legalEntityId], enabled: !!legalEntityId,
    queryFn: ({ signal }) => http.get<TaxParameter[]>(`${base}/tax-parameters`, { legalEntityId }, signal) });
}
export function usePayeeProfile(partnerId: number | null) {
  const le = useLe();
  return useQuery({ queryKey: ['agy-payee', le, partnerId], enabled: partnerId !== null,
    queryFn: ({ signal }) => http.get<PayeeProfile>(`/agy/partners/${partnerId}/tax-profile`, undefined, signal) });
}
export function useSavePayeeProfile() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { partnerId: number; body: PayeeProfileInput & { rowVersion: string } }) =>
      http.put<PayeeProfile>(`/agy/partners/${v.partnerId}/tax-profile`, v.body),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['agy-payee'] }),
  });
}
function useCm<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['agy-commission'] }) });
}
export const useRecordInvoice = () =>
  useCm((v: { id: number; invoiceNo: string; invoiceSeries: string; invoiceDate: string; lookupCode?: string; amountExVat: number; vatAmount: number;
    rowVersion: string }) => http.post<StatementWithTax>(`${base}/statements/${v.id}/invoice`, v));
export const useMarkPaidWithMethod = () =>
  useCm((v: { id: number; rowVersion: string; paymentReference: string; paidDate: string; paymentMethod: string }) =>
    http.post<StatementWithTax>(`${base}/statements/${v.id}/mark-paid`, v));
export const useAccountingSync = () => useCm((v: { legalEntityId: number }) => http.post<SyncResult>(`${base}/accounting/sync`, v));

export function usePitRegister(f: { legalEntityId?: number; from: string; to: string }) {
  const le = useLe();
  return useQuery({ queryKey: ['agy-commission', 'pit', le, f], enabled: !!f.legalEntityId,
    queryFn: ({ signal }) => http.get<PitRow[]>(`${base}/reports/pit`, f, signal) });
}
export function useDeferred(f: { legalEntityId?: number; projectId?: number; asOf?: string }) {
  const le = useLe();
  return useQuery({ queryKey: ['agy-commission', 'deferred', le, f], enabled: !!f.legalEntityId,
    queryFn: ({ signal }) => http.get<DeferredRow[]>(`${base}/reports/deferred`, f, signal) });
}
export function useRecognised(f: { legalEntityId?: number; from: string; to: string }) {
  const le = useLe();
  return useQuery({ queryKey: ['agy-commission', 'recognised', le, f], enabled: !!f.legalEntityId,
    queryFn: ({ signal }) => http.get<RecognisedRow[]>(`${base}/reports/recognised`, f, signal) });
}

/** Authenticated CSV download (reports, HROnline export); one retry after a token refresh. */
export async function downloadCsv(path: string, query: Record<string, string | number | undefined>, fileName: string, retried = false): Promise<void> {
  const headers: Record<string, string> = { 'X-LandBase-Client': 'web', 'Accept-Language': 'vi' };
  const token = useAuthStore.getState().accessToken;
  if (token) headers.Authorization = `Bearer ${token}`;
  const le = useLegalEntityStore.getState().current;
  if (le) headers['X-Legal-Entity-Id'] = le;
  const qs = new URLSearchParams(Object.entries(query).filter(([, v]) => v !== undefined && v !== '').map(([k, v]) => [k, String(v)])).toString();
  const res = await fetch(`${API_BASE}${path}${qs ? `?${qs}` : ''}`, { headers, credentials: 'same-origin' });
  if (res.status === 401 && !retried && (await refreshAccessToken())) return downloadCsv(path, query, fileName, true);
  if (!res.ok) {
    const env = (await res.json().catch(() => null)) as ApiEnvelope<unknown> | null;
    throw new HttpError(res.status, env?.error?.code ?? `HTTP_${res.status}`, env?.error?.message ?? res.statusText, env?.error?.details, env?.traceId);
  }
  const url = URL.createObjectURL(await res.blob());
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  a.click();
  URL.revokeObjectURL(url);
}

/** Client-side checks mirroring the server (the server is the authority). Returns i18n keys. */
export function validatePayeeProfile(v: PayeeProfileInput): string[] {
  const errs: string[] = [];
  if (!(PAYEE_TYPES as readonly string[]).includes(v.payeeType)) errs.push('commission.tax.err.payeeType');
  if (v.payeeType === 'NHAN_VIEN' && !/^[A-Z0-9][A-Z0-9_.-]{1,49}$/.test((v.employeeCode ?? '').trim().toUpperCase())) errs.push('commission.tax.err.employeeCode');
  if (v.payeeType === 'CA_NHAN') {
    if (!v.identityDocumentId) errs.push('commission.tax.err.identityDoc');
    if (!v.acknowledgeLegalWarning) errs.push('commission.tax.err.acknowledge');
    if ((v.pitCommitmentDocumentId === undefined) !== (v.pitCommitmentYear === undefined)) errs.push('commission.tax.err.commitment');
  }
  return errs;
}

/** What the payee will receive: amount before VAT + VAT on the invoice − PIT withheld (as the server computes it). */
export function netPayable(total: number, vat: number | null | undefined, pit: number | null | undefined): number {
  return total + (vat ?? 0) - (pit ?? 0);
}

/** Parameters missing for the whole legal entity (banner): codes without an approved version today. */
export function missingParameters(params: TaxParameter[] | undefined): string[] {
  return (params ?? []).filter((p) => !p.configured).map((p) => p.ruleCode);
}
