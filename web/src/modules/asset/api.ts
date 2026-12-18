import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Movement = { id: number; movementType: string; movedOn: string; fromLocation: string | null; toLocation: string | null;
  fromCustodianUserId: number | null; toCustodianUserId: number | null; fromProjectId: number | null; toProjectId: number | null; note: string | null };
export type Asset = { id: number; assetCode: string; assetName: string; category: string; serialNo: string | null; acquisitionDate: string; acquisitionCost: number;
  purchaseOrderId: number | null; projectId: number | null; location: string | null; custodianUserId: number | null; note: string | null; status: string;
  disposalReason: string | null; disposalValue: number | null; disposalRequestedBy: number | null; disposedAt: string | null; rowVersion: string; movements: Movement[] };
export type ProjectOption = { id: number; projectCode: string; projectName: string };
export type AssetAction = 'transfer' | 'dispose' | 'withdraw';

const useLe = () => useLegalEntityStore((s) => s.current);

export function useAssets(params: { status?: string; q?: string }) {
  const le = useLe();
  return useQuery({ queryKey: ['ast', 'assets', le, params], queryFn: ({ signal }) => http.get<{ items: Asset[]; total: number }>('/ast/assets', params, signal) });
}
export function useAsset(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['ast', 'asset', le, id], queryFn: ({ signal }) => http.get<Asset>(`/ast/assets/${id}`, undefined, signal) });
}
export function useProjectOptions() {
  const le = useLe();
  return useQuery({ queryKey: ['ast', 'projects', le], queryFn: ({ signal }) => http.get<{ items: ProjectOption[] }>('/prj/projects', { pageSize: 200 }, signal) });
}

function useAstMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['ast'] }) });
}
export const useRegisterAsset = () => useAstMutation((v: Record<string, unknown>) => http.post<Asset>('/ast/assets', v));
export const useTransfer = () =>
  useAstMutation((v: { id: number; rowVersion: string; location?: string; projectId?: number; custodianUserId?: number; movedOn?: string; note?: string }) =>
    http.post<Asset>(`/ast/assets/${v.id}/transfer`, v));
export const useDisposal = () =>
  useAstMutation((v: { id: number; action: 'dispose' | 'withdraw-disposal'; rowVersion: string; reason: string; disposalValue?: number }) =>
    http.post<Asset>(`/ast/assets/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason, disposalValue: v.disposalValue }));

/** What a manager may do with an asset in this status (the server checks again). */
export function assetActions(status: string, canManage: boolean): AssetAction[] {
  if (!canManage) return [];
  return status === 'ACTIVE' ? ['transfer', 'dispose'] : status === 'PENDING_DISPOSAL' ? ['withdraw'] : [];
}
/** Parses a VND amount typed with dots or spaces; empty → undefined. */
export function parseVnd(s: string): number | undefined {
  const t = s.replace(/[\s.]/g, '').replace(',', '.');
  return t ? Math.round(Number(t)) || 0 : undefined;
}

// ---------------------------------------------------------------- depreciation (ADR-042)
export type AssetDepreciation = { assetId: number; usefulLifeMonths: number | null; depreciationStartDate: string | null; residualValue: number;
  depreciable: number; monthlyAmount: number; accumulated: number; netBookValue: number; setupLocked: boolean };
export type DepreciationLine = { id: number; assetId: number; assetCode: string; assetName: string; category: string; projectId: number | null; monthIndex: number;
  amount: number; accumulatedBefore: number; accumulatedAfter: number };
export type DepreciationRun = { id: number; runNo: string; periodCode: string; periodEndDate: string; totalAmount: number; assetCount: number; status: string;
  createdBy: number | null; confirmedBy: number | null; confirmedAt: string | null; cancelReason: string | null; rowVersion: string; lines: DepreciationLine[] };

export function useAssetDepreciation(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['ast', 'dep', le, id], queryFn: ({ signal }) => http.get<AssetDepreciation>(`/ast/assets/${id}/depreciation`, undefined, signal) });
}
export function useDepreciationRuns() {
  const le = useLe();
  return useQuery({ queryKey: ['ast', 'runs', le], queryFn: ({ signal }) => http.get<DepreciationRun[]>('/ast/depreciation-runs', undefined, signal) });
}
export function useDepreciationRun(id: number | null) {
  const le = useLe();
  return useQuery({ queryKey: ['ast', 'run', le, id], enabled: id != null,
    queryFn: ({ signal }) => http.get<DepreciationRun>(`/ast/depreciation-runs/${id}`, undefined, signal) });
}
export const useSetupDepreciation = () =>
  useAstMutation((v: { id: number; rowVersion: string; usefulLifeMonths: number; depreciationStartDate: string; residualValue: number }) =>
    http.put<AssetDepreciation>(`/ast/assets/${v.id}/depreciation`, v));
export const usePrepareRun = () => useAstMutation((v: { periodCode: string }) => http.post<DepreciationRun>('/ast/depreciation-runs', v));
export const useRunAction = () =>
  useAstMutation((v: { id: number; action: 'confirm' | 'cancel'; rowVersion: string; reason?: string }) =>
    http.post<DepreciationRun>(`/ast/depreciation-runs/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));

/** Run actions for the current user: the preparer may recalculate / cancel a draft; only someone else confirms it. */
export function runActions(run: { status: string; createdBy: number | null }, me: number | undefined, canPrepare: boolean, canConfirm: boolean) {
  if (run.status !== 'DRAFT') return [];
  const out: ('recalculate' | 'confirm' | 'cancel')[] = [];
  if (canPrepare) out.push('recalculate');
  if (canConfirm && me != null && run.createdBy !== me) out.push('confirm');
  if (canPrepare) out.push('cancel');
  return out;
}
