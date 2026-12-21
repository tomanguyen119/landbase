import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';
import { useIdempotentMutation } from '../../platform/http/idempotency';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type Account = {
  id: number; legalEntityId: number; accountCode: string; accountName: string; parentAccountId: number | null; accountType: string; normalBalance: string;
  isPosting: boolean; requiresProject: boolean; status: string; used: boolean; rowVersion: string;
};
export type Period = { id: number; legalEntityId: number; periodCode: string; startDate: string; endDate: string; status: string; lockedAt: string | null; rowVersion: string };
export type JournalLine = { id: number; lineNo: number; accountId: number; accountCode: string; accountName: string; debit: number; credit: number;
  description: string | null; projectId: number | null };
export type Journal = {
  id: number; legalEntityId: number; entryNo: string; entryDate: string; periodId: number; periodCode: string; description: string; sourceType: string;
  reversalOfEntryId: number | null; reversedByEntryId: number | null; totalDebit: number; totalCredit: number; status: string; createdBy: number | null;
  createdAt: string; submittedBy: number | null; postedBy: number | null; postedAt: string | null; statusReason: string | null; rowVersion: string;
  lines: JournalLine[]; sourceId?: number | null; sourceNo?: string | null;
};
export type TrialBalance = {
  from: string; to: string; totalPeriodDebit: number; totalPeriodCredit: number; balanced: boolean;
  rows: { accountId: number; accountCode: string; accountName: string; openingDebit: number; openingCredit: number; periodDebit: number; periodCredit: number;
    closingDebit: number; closingCredit: number }[];
};
export type LineInput = { accountId: number | ''; debit: string; credit: string; description: string };
export type JournalAction = 'submit' | 'return' | 'post' | 'cancel';

export const ACCOUNT_TYPES = ['ASSET', 'LIABILITY', 'EQUITY', 'REVENUE', 'EXPENSE', 'OFF_BALANCE'] as const;
export const ENTRY_STATUSES = ['DRAFT', 'SUBMITTED', 'POSTED', 'CANCELLED'] as const;

const useLe = () => useLegalEntityStore((s) => s.current);

export function useAccounts(postingOnly = false) {
  const le = useLe();
  return useQuery({ queryKey: ['gl', 'accounts', le, postingOnly], queryFn: ({ signal }) => http.get<Account[]>('/gl/accounts', { postingOnly }, signal) });
}
export function usePeriods() {
  const le = useLe();
  return useQuery({ queryKey: ['gl', 'periods', le], queryFn: ({ signal }) => http.get<Period[]>('/gl/periods', undefined, signal) });
}
export function useJournals(params: { status?: string; periodCode?: string; q?: string; page?: number }) {
  const le = useLe();
  return useQuery({ queryKey: ['gl', 'entries', le, params], queryFn: ({ signal }) => http.get<Paged<Journal>>('/gl/entries', params, signal) });
}
export function useJournal(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['gl', 'entry', le, id], queryFn: ({ signal }) => http.get<Journal>(`/gl/entries/${id}`, undefined, signal) });
}
export function useTrialBalance(from: string, to: string) {
  const le = useLe();
  return useQuery({ queryKey: ['gl', 'tb', le, from, to], queryFn: ({ signal }) => http.get<TrialBalance>('/gl/trial-balance', { from, to }, signal) });
}

function useGlMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['gl'] }) });
}
export const useCreateAccount = () =>
  useGlMutation((v: { accountCode: string; accountName: string; parentAccountId?: number; accountType: string; normalBalance: string; isPosting: boolean;
    requiresProject: boolean }) => http.post<Account>('/gl/accounts', v));
export const useCreatePeriod = () => useGlMutation((v: { periodCode: string }) => http.post<Period>('/gl/periods', v));
export const useLockPeriod = () => useGlMutation((v: { id: number; rowVersion: string }) => http.post<Period>(`/gl/periods/${v.id}/lock`, v));
export const useCreateJournal = () =>
  useIdempotentMutation((v: { entryDate: string; description: string; lines: ReturnType<typeof toLines> }, idempotencyKey) =>
    http.post<Journal>('/gl/entries', v, { idempotencyKey }), [['gl']]);
export const useJournalAction = () =>
  useGlMutation((v: { id: number; action: JournalAction; rowVersion: string; reason?: string }) =>
    http.post<Journal>(`/gl/entries/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export const useReverseJournal = () => useGlMutation((v: { id: number; entryDate: string }) => http.post<Journal>(`/gl/entries/${v.id}/reverse`, v));

const num = (s: string) => Math.round(Number(s.replace(/[.,\s]/g, '')) || 0);

/** Lines as sent to the server; empty rows are dropped. */
export function toLines(rows: LineInput[]) {
  return rows.filter((r) => r.accountId !== '' && (num(r.debit) > 0 || num(r.credit) > 0))
    .map((r) => ({ accountId: Number(r.accountId), debit: num(r.debit), credit: num(r.credit), description: r.description.trim() || null }));
}
export function totals(rows: LineInput[]) {
  const l = toLines(rows);
  const debit = l.reduce((s, x) => s + x.debit, 0);
  const credit = l.reduce((s, x) => s + x.credit, 0);
  return { debit, credit, balanced: debit === credit && debit > 0 && l.length >= 2 };
}

/** Steps offered on screen: the preparer submits / cancels; a poster (not the preparer, checked by the server) posts or returns. */
export function journalActions(j: Pick<Journal, 'status' | 'createdBy' | 'submittedBy'>, me: number | undefined, canCreate: boolean, canPost: boolean): JournalAction[] {
  const own = me != null && (j.createdBy === me || j.submittedBy === me);
  const a: JournalAction[] = [];
  if (j.status === 'DRAFT' && canCreate) a.push('submit', 'cancel');
  if (j.status === 'SUBMITTED' && canPost && !own) a.push('post', 'return');
  if (j.status === 'SUBMITTED' && canCreate) a.push('cancel');
  return a;
}
export const needsReason = (a: JournalAction) => a === 'return' || a === 'cancel';

// ---------------------------------------------------------------- automatic journal drafts (ADR-041)
export const POSTING_SOURCES = ['RECEIPT', 'GOODS_RECEIPT', 'DEPRECIATION', 'COMMISSION_STATEMENT', 'COMMISSION_PAYMENT', 'COMMISSION_RECOGNITION',
  'COMMISSION_REVERSAL', 'SUPPLIER_INVOICE', 'SUPPLIER_PAYMENT', 'CUSTOMER_REFUND'] as const;
export type PostingRule = { id: number; legalEntityId: number; sourceType: string; variant: string | null; debitAccountId: number; debitAccountCode: string;
  creditAccountId: number; creditAccountCode: string; description: string | null; status: string; createdAt: string; rowVersion: string };
export type AutoEntryResult = { legalEntityId: number; periodCode: string; created: number; alreadyJournalised: number; entryIds: number[];
  missingRules: { sourceType: string; variant: string | null; documents: number; amount: number }[];
  failures: { sourceType: string; sourceNo: string; message: string }[] };

export function usePostingRules() {
  const le = useLe();
  return useQuery({ queryKey: ['gl', 'rules', le], queryFn: ({ signal }) => http.get<PostingRule[]>('/gl/posting-rules', undefined, signal) });
}
export const useCreatePostingRule = () =>
  useGlMutation((v: { sourceType: string; variant?: string; debitAccountId: number; creditAccountId: number; description?: string; confirmRevenueAccount?: boolean }) =>
    http.post<PostingRule>('/gl/posting-rules', v));
export const useDeactivatePostingRule = () =>
  useGlMutation((v: { id: number; rowVersion: string }) => http.post<PostingRule>(`/gl/posting-rules/${v.id}/deactivate`, { rowVersion: v.rowVersion }));
export const usePrepareAutoEntries = () => useGlMutation((v: { periodId: number }) => http.post<AutoEntryResult>('/gl/auto-entries', v));

/** Rule form → request: an empty variant means "every variant without its own rule". */
export function toRuleRequest(f: { sourceType: string; variant: string; debitAccountId: string; creditAccountId: string; description: string;
  confirmRevenueAccount?: boolean }) {
  return {
    sourceType: f.sourceType, debitAccountId: Number(f.debitAccountId), creditAccountId: Number(f.creditAccountId),
    ...(f.variant.trim() ? { variant: f.variant.trim().toUpperCase() } : {}), ...(f.description.trim() ? { description: f.description.trim() } : {}),
    ...(f.confirmRevenueAccount ? { confirmRevenueAccount: true } : {}),
  };
}

/**
 * ADR-117 (A06 audit): a RECEIPT rule crediting a REVENUE account (or a CUSTOMER_REFUND rule debiting one) books customer money – deposits,
 * instalments before handover – as revenue. The server refuses it unless the chief accountant confirms that choice; the form says so first.
 */
export function customerMoneyAsRevenue(sourceType: string, debitType: string | undefined, creditType: string | undefined) {
  return (sourceType === 'RECEIPT' && creditType === 'REVENUE') || (sourceType === 'CUSTOMER_REFUND' && debitType === 'REVENUE');
}
