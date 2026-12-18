import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type CampaignCost = {
  id: number; costDate: string; amount: number; description: string; vendorName: string | null; documentId: number | null; status: string;
  voidedBy: number | null; voidedAt: string | null; voidReason: string | null; createdBy: number | null; createdAt: string;
};
export type CampaignStats = {
  costTotal: number; leads: number; openLeads: number; converted: number; closedLeads: number; costPerLead: number | null;
  costPerConversion: number | null; conversionRatePct: number | null; budgetUsedPct: number | null;
};
export type Campaign = {
  id: number; campaignCode: string; campaignName: string; legalEntityId: number; projectId: number | null; channel: string; utmCampaign: string | null;
  startDate: string; endDate: string | null; plannedBudget: number | null; ownerUserId: number; note: string | null; status: string;
  statusReason: string | null; createdBy: number | null; createdAt: string; rowVersion: string; stats: CampaignStats; costs: CampaignCost[];
};
export type ProjectOption = { id: number; projectCode: string; projectName: string };

export const CAMPAIGN_STATUSES = ['DRAFT', 'ACTIVE', 'PAUSED', 'ENDED', 'CANCELLED'] as const;
export const CHANNELS = ['WEBSITE', 'FACEBOOK', 'ZALO', 'GOOGLE', 'TIKTOK', 'EVENT', 'REFERRAL', 'AGENCY', 'WALK_IN', 'HOTLINE', 'IMPORT', 'OTHER'] as const;
export type CampaignAction = 'activate' | 'pause' | 'resume' | 'end' | 'cancel';

const useLe = () => useLegalEntityStore((s) => s.current);

export function useCampaigns(params: { projectId?: number; status?: string; channel?: string; q?: string; page?: number }) {
  const le = useLe();
  return useQuery({ queryKey: ['mkt', 'campaigns', le, params], queryFn: ({ signal }) => http.get<Paged<Campaign>>('/mkt/campaigns', params, signal) });
}
export function useCampaign(id: number) {
  const le = useLe();
  return useQuery({ queryKey: ['mkt', 'campaign', le, id], queryFn: ({ signal }) => http.get<Campaign>(`/mkt/campaigns/${id}`, undefined, signal) });
}
export function useProjectOptions() {
  const le = useLe();
  return useQuery({ queryKey: ['mkt', 'projects', le], queryFn: ({ signal }) => http.get<Paged<ProjectOption>>('/prj/projects', { pageSize: 200 }, signal) });
}

function useMktMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => { for (const k of ['mkt', 'crm']) void qc.invalidateQueries({ queryKey: [k] }); } });
}
export type CampaignInput = { projectId?: number; campaignCode: string; campaignName: string; channel: string; utmCampaign?: string; startDate: string;
  endDate?: string; plannedBudget?: number; note?: string };
export const useCreateCampaign = () => useMktMutation((v: CampaignInput) => http.post<Campaign>('/mkt/campaigns', v));
export const useCampaignAction = () =>
  useMktMutation((v: { id: number; action: CampaignAction; rowVersion: string; reason?: string }) =>
    http.post<Campaign>(`/mkt/campaigns/${v.id}/${v.action}`, { rowVersion: v.rowVersion, reason: v.reason }));
export const useAddCost = () =>
  useMktMutation((v: { id: number; costDate: string; amount: number; description: string; vendorName?: string }) =>
    http.post<Campaign>(`/mkt/campaigns/${v.id}/costs`, v));
export const useVoidCost = () =>
  useMktMutation((v: { costId: number; reason: string }) => http.post<Campaign>(`/mkt/costs/${v.costId}/void`, { reason: v.reason }));

/** Steps a campaign offers on screen; reasons are asked for pause and cancel. */
export function campaignActions(status: string, manage: boolean): CampaignAction[] {
  if (!manage) return [];
  return ({ DRAFT: ['activate', 'cancel'], ACTIVE: ['pause', 'end'], PAUSED: ['resume', 'end'] } as Record<string, CampaignAction[]>)[status] ?? [];
}
export const needsReason = (a: CampaignAction) => a === 'pause' || a === 'cancel';
