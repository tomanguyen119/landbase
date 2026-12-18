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
