import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useIdempotentMutation } from '../../platform/http/idempotency';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

/** ADR-097 – payables, payment requests and payments, cash books / bank accounts and statements, customer refunds, plan vs actual. */
export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

export type ApInvoice = {
  id: number; legalEntityId: number; supplierId: number; supplierName: string; source: string; orderId: number | null; orderNo: string | null;
  contractRef: string | null; projectId: number | null; costCode: string | null; invoiceNo: string; invoiceDate: string; dueDate: string | null;
  amountBeforeTax: number; vatAmount: number; totalAmount: number; status: string; rowVersion: string; matchStatus: string; matchExcess: number;
  orderedAmount: number | null; receivedAmount: number | null; invoicedToDate: number | null;
};
export type OpenInvoice = {
  id: number; supplierId: number; supplierName: string; invoiceNo: string; invoiceDate: string; dueDate: string | null; totalAmount: number; paid: number;
  reserved: number; outstanding: number; daysOverdue: number | null; bucket: string; orderNo: string | null; contractRef: string | null; matchStatus: string;
};
export type ApAging = { asOf: string; buckets: string[]; rows: { supplierId: number; supplierName: string; buckets: Record<string, number>; total: number;
  invoiceCount: number }[]; totals: Record<string, number>; total: number };
export type SupplierLedger = { supplierId: number; supplierName: string; from: string; to: string; openingBalance: number; totalIncrease: number;
  totalDecrease: number; closingBalance: number; lines: { date: string; kind: string; documentNo: string; description: string | null; increase: number;
  decrease: number; balance: number }[] };

export type PostingInfo = { sourceType: string; variant: string | null; ruleConfigured: boolean; entryNo: string | null; entryStatus: string | null };
export type Payment = {
  id: number; legalEntityId: number; paymentNo: string; requestId: number; requestNo: string; cashAccountId: number; cashAccountCode: string; payeeType: string;
  payeeName: string; paymentDate: string; amount: number; method: string; payeeBankAccountNo: string | null; bankReference: string | null; note: string | null;
  status: string; reversedAt: string | null; reverseReason: string | null; posting: PostingInfo | null;
};
export type PaymentRequest = {
  id: number; legalEntityId: number; requestNo: string; payeeType: string; supplierId: number | null; refundId: number | null; projectId: number | null;
  costCode: string | null; purpose: string; amount: number; method: string; payeeName: string; payeeBankName: string | null; payeeBankAccountNo: string | null;
  payeeBankAccountName: string | null; dueDate: string | null; budgetCheck: string; budgetNote: string | null; status: string; createdBy: number | null;
  createdAt: string; approvedBy: number | null; statusReason: string | null; rowVersion: string; bankChangePending: boolean;
  allocations: { invoiceId: number; invoiceNo: string; dueDate: string | null; invoiceTotal: number; amount: number }[]; payments: Payment[];
};
export type PaymentRequestListItem = { id: number; requestNo: string; payeeType: string; payeeName: string; purpose: string; amount: number; method: string;
  dueDate: string | null; budgetCheck: string; status: string; createdAt: string };

export type CashAccount = { id: number; legalEntityId: number; accountCode: string; accountName: string; kind: string; bankName: string | null;
  bankAccountNo: string | null; openingBalance: number; openingDate: string; glAccountId: number | null; status: string; rowVersion: string; balance: number };
export type CashBook = { account: CashAccount; from: string; to: string; openingBalance: number; totalIn: number; totalOut: number; closingBalance: number;
  lines: { date: string; kind: string; documentId: number; documentNo: string; description: string | null; in: number; out: number; balance: number }[] };
export type StatementLine = { id: number; statementId: number; lineNo: number; txnDate: string; direction: string; amount: number; description: string | null;
  reference: string | null; matchStatus: string; suggestedKind: string | null; suggestedId: number | null; matchedKind: string | null; matchedId: number | null;
  ignoreReason: string | null; documentNo: string | null };
export type Statement = { id: number; statementNo: string; cashAccountId: number; fileName: string; dateFrom: string; dateTo: string; lineCount: number;
  skippedCount: number; totalIn: number; totalOut: number; closingBalance: number | null; createdAt: string; lines: StatementLine[]; matched: number;
  suggested: number; unmatched: number };
export type StatementImport = { statement: Statement | null; imported: number; duplicates: number; problems: { line: number; message: string }[] };
export type MatchCandidate = { kind: string; id: number; documentNo: string; date: string; amount: number; reference: string | null };

export type Refund = { id: number; refundNo: string; customerId: number; customerName: string | null; transactionId: number | null; transactionNo: string | null;
  contractId: number | null; reasonType: string; reason: string; amount: number; method: string; payeeName: string; bankName: string | null;
  bankAccountNo: string | null; bankAccountName: string | null; status: string; statusReason: string | null; createdBy: number | null; rowVersion: string;
  receivedForTransaction: number | null; requested: number; paid: number };

export type PayablesSettings = { matchTolerancePct: number | null; matchToleranceAmount: number | null; budgetCheck: string; isDefault: boolean };
export type PlanActual = { from: string; to: string; months: { month: string; plannedIn: number | null; actualIn: number | null; plannedOut: number | null;
  actualOut: number | null }[]; actualByCostCode: { costCode: string | null; actualOut: number }[]; planInVisible: boolean; planOutVisible: boolean;
  actualVisible: boolean };

/** ADR-117 (A06 audit): the figures never mixed – a part is null when the viewer may not see its source. */
export type ProjectPosition = {
  projectId: number; legalEntityId: number; projectCode: string; projectName: string; asOf: string;
  contracts: { signedCount: number; signedValueExVat: number; signedVatAmount: number; signedValueIncVat: number; signedMaintenanceFee: number;
    inProgressCount: number; inProgressValueIncVat: number; endedCount: number } | null;
  receivables: { schedules: number; scheduled: number; collected: number; waived: number; outstanding: number; notDue: number; noDueDate: number;
    dueInGrace: number; overdue: number; maintenanceFeeOutstanding: number } | null;
  cashIn: { confirmedReceipts: number; confirmed: number; allocated: number; depositAllocated: number; unallocated: number; pendingReceipts: number;
    pending: number } | null;
  revenue: { recognised: number; notPostedYet: number; revenueAccounts: number; postedEntries: number } | null;
  costs: { budgetId: number | null; budgetVersionNo: number | null; budget: number | null; committed: number | null; received: number | null;
    remainingBudget: number | null; paidToSuppliers: number | null; customerRefundsPaid: number | null; actual: number | null } | null;
  notAvailable: string[]; hiddenCount: number;
};

/** One row per figure of the position, in the order shown; null = hidden (no permission on the source). */
export function positionRows(p: ProjectPosition): { key: string; group: string; value: number | null }[] {
  const c = p.contracts, r = p.receivables, m = p.cashIn, v = p.revenue, k = p.costs;
  return [
    { key: 'contractValueIncVat', group: 'contract', value: c?.signedValueIncVat ?? null },
    { key: 'contractValueExVat', group: 'contract', value: c?.signedValueExVat ?? null },
    { key: 'receivableOutstanding', group: 'receivable', value: r?.outstanding ?? null },
    { key: 'receivableOverdue', group: 'receivable', value: r?.overdue ?? null },
    { key: 'cashConfirmed', group: 'cash', value: m?.confirmed ?? null },
    { key: 'cashUnallocated', group: 'cash', value: m?.unallocated ?? null },
    { key: 'revenueRecognised', group: 'revenue', value: v?.recognised ?? null },
    { key: 'budget', group: 'cost', value: k?.budget ?? null },
    { key: 'committed', group: 'cost', value: k?.committed ?? null },
    { key: 'actual', group: 'cost', value: k?.actual ?? null },
    { key: 'received', group: 'cost', value: k?.received ?? null },
    { key: 'paidToSuppliers', group: 'cost', value: k?.paidToSuppliers ?? null },
    { key: 'remainingBudget', group: 'cost', value: k?.remainingBudget ?? null },
  ];
}

export const REQUEST_STATUSES = ['DRAFT', 'PENDING_APPROVAL', 'APPROVED', 'PAID', 'CANCELLED'] as const;
export const REFUND_REASONS = ['CANCELLATION', 'OVERPAYMENT', 'PAYMENT_METHOD_CHANGE', 'OTHER'] as const;
export const METHODS = ['BANK_TRANSFER', 'CASH'] as const;

const useLe = () => useLegalEntityStore((s) => s.current);
function useFinQuery<T>(key: unknown[], path: string, params?: Record<string, string | number | boolean | undefined>, enabled = true) {
  const le = useLe();
  return useQuery({ queryKey: ['fin', ...key, le, params], enabled, queryFn: ({ signal }) => http.get<T>(path, params, signal) });
}

export const useApInvoices = (params: { status?: string; q?: string }) => useFinQuery<ApInvoice[]>(['ap'], '/pur/supplier-invoices', params);
export const useOpenInvoices = (supplierId?: number) => useFinQuery<OpenInvoice[]>(['open', supplierId], '/fin/payables/open', { supplierId }, supplierId !== undefined);
export const useAging = () => useFinQuery<ApAging>(['aging'], '/fin/payables/aging');
export const useSupplierLedger = (id: number | undefined) => useFinQuery<SupplierLedger>(['ledger', id], `/fin/payables/suppliers/${id}/ledger`, undefined, id !== undefined);
export const usePaymentRequests = (params: { status?: string; q?: string; page?: number }) =>
  useFinQuery<Paged<PaymentRequestListItem>>(['requests'], '/fin/payment-requests', params);
export const usePaymentRequest = (id: number | undefined) => useFinQuery<PaymentRequest>(['request', id], `/fin/payment-requests/${id}`, undefined, id !== undefined);
export const useCashAccounts = () => useFinQuery<CashAccount[]>(['accounts'], '/fin/cash-accounts');
export const useCashBook = (id: number | undefined) => useFinQuery<CashBook>(['book', id], `/fin/cash-accounts/${id}/book`, undefined, id !== undefined);
export const useStatements = (cashAccountId: number | undefined) => useFinQuery<Statement[]>(['statements', cashAccountId], '/fin/statements', { cashAccountId },
  cashAccountId !== undefined);
export const useStatement = (id: number | undefined) => useFinQuery<Statement>(['statement', id], `/fin/statements/${id}`, undefined, id !== undefined);
export const useCandidates = (lineId: number | undefined) => useFinQuery<MatchCandidate[]>(['candidates', lineId], `/fin/statement-lines/${lineId}/candidates`, undefined,
  lineId !== undefined);
export const useRefunds = (status?: string) => useFinQuery<Refund[]>(['refunds'], '/fin/refunds', { status });
export const useSettings = () => useFinQuery<PayablesSettings>(['settings'], '/fin/settings');
export const useProjectPosition = (projectId: number | undefined) =>
  useFinQuery<ProjectPosition>(['position', projectId], `/fin/projects/${projectId}/position`, undefined, projectId !== undefined);
export const usePlanActual = (params: { from?: string; to?: string; projectId?: number; costCode?: string }) =>
  useFinQuery<PlanActual>(['plan-actual'], '/rpt/cash-flow/plan-actual', params);

function useFinMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['fin'] }) });
}

export const useRecordInvoice = () => useIdempotentMutation((v: Record<string, unknown>, idempotencyKey) =>
  http.post<ApInvoice>('/pur/supplier-invoices', v, { idempotencyKey }), [['fin']]);
export const useCreateRequest = () => useIdempotentMutation((v: Record<string, unknown>, idempotencyKey) =>
  http.post<PaymentRequest>('/fin/payment-requests', v, { idempotencyKey }), [['fin']]);
export type RequestAction = 'submit' | 'cancel';
export const useRequestAction = () => useFinMutation((v: { id: number; action: RequestAction; rowVersion: string; reason?: string }) =>
  http.post<PaymentRequest>(`/fin/payment-requests/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export const usePay = () => useIdempotentMutation((v: { id: number; cashAccountId: number; paymentDate?: string; bankReference?: string; note?: string;
  rowVersion: string }, idempotencyKey) => http.post<PaymentRequest>(`/fin/payment-requests/${v.id}/pay`, v, { idempotencyKey }), [['fin']]);
export const useReversePayment = () => useFinMutation((v: { id: number; reason: string }) => http.post<PaymentRequest>(`/fin/payments/${v.id}/reverse`, v));
export const useCreateCashAccount = () => useFinMutation((v: Record<string, unknown>) => http.post<CashAccount>('/fin/cash-accounts', v));
export const useImportStatement = () => useFinMutation((v: { cashAccountId: number; file: File }) => {
  const form = new FormData();
  form.append('file', v.file);
  return http.upload<StatementImport>(`/fin/cash-accounts/${v.cashAccountId}/statements`, form);
});
export const useConfirmMatch = () => useFinMutation((v: { lineId: number; kind?: string; documentId?: number }) =>
  http.post<StatementLine>(`/fin/statement-lines/${v.lineId}/confirm`, { kind: v.kind, documentId: v.documentId }));
export const useIgnoreLine = () => useFinMutation((v: { lineId: number; reason: string }) =>
  http.post<StatementLine>(`/fin/statement-lines/${v.lineId}/ignore`, { reason: v.reason }));
export const useUnmatchLine = () => useFinMutation((v: { lineId: number; reason: string }) =>
  http.post<StatementLine>(`/fin/statement-lines/${v.lineId}/unmatch`, { reason: v.reason }));
export const useCreateRefund = () => useIdempotentMutation((v: Record<string, unknown>, idempotencyKey) =>
  http.post<Refund>('/fin/refunds', v, { idempotencyKey }), [['fin']]);
export const useRefundAction = () => useFinMutation((v: { id: number; action: 'submit' | 'cancel'; rowVersion: string; reason?: string }) =>
  http.post<Refund>(`/fin/refunds/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export const useSaveSettings = () => useFinMutation((v: { matchTolerancePct: number | null; matchToleranceAmount: number | null; budgetCheck: string }) =>
  http.put<PayablesSettings>('/fin/settings', v));

// ---------------------------------------------------------------- pure helpers (tested)

/** "1.000.000", "1 000 000" → 1000000; empty / unreadable → 0. Money is in whole đồng. */
export const parseMoney = (s: string) => Math.round(Number(s.replace(/[.,\s]/g, '')) || 0);

/** Allocation rows as sent: positive amounts only, each invoice once, never above what is still open. */
export function toAllocations(rows: { invoiceId: number; amount: string }[], open: Pick<OpenInvoice, 'id' | 'outstanding' | 'reserved'>[]) {
  const seen = new Set<number>();
  const out: { invoiceId: number; amount: number }[] = [];
  for (const r of rows) {
    const amount = parseMoney(r.amount);
    const inv = open.find((o) => o.id === r.invoiceId);
    if (amount <= 0 || !inv || seen.has(r.invoiceId)) continue;
    seen.add(r.invoiceId);
    out.push({ invoiceId: r.invoiceId, amount: Math.min(amount, Math.max(0, inv.outstanding - inv.reserved)) });
  }
  return out;
}

/** Steps offered on a request: the author submits / cancels; a payer (not the author – checked again by the server) pays an approved one. */
export function requestActions(r: Pick<PaymentRequest, 'status' | 'createdBy'>, me: number | undefined, canRequest: boolean, canExecute: boolean) {
  const a: ('submit' | 'cancel' | 'pay')[] = [];
  if (r.status === 'DRAFT' && canRequest) a.push('submit');
  if (['DRAFT', 'PENDING_APPROVAL', 'APPROVED'].includes(r.status) && canRequest) a.push('cancel');
  if (r.status === 'APPROVED' && canExecute && me !== undefined && r.createdBy !== me) a.push('pay');
  return a;
}
