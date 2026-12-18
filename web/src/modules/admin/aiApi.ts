import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';

/** AI platform administration (09 §2, ADR-012/049): kill switch, providers (secret NAME only), models, profiles, budgets, usage, data policies. */
export type AiSetting = { aiEnabled: boolean; disabledReason: string | null; updatedAt: string | null };
export type AiProvider = { id: number; providerCode: string; displayName: string; baseUrl: string | null; apiKeySecretName: string; dataResidency: string;
  isActive: boolean; secretPresent: boolean };
export type AiModel = { id: number; providerId: number; modelKey: string; displayName: string; capabilitiesJson: string; maxOutputTokens: number;
  inputCostPerMTok: number; outputCostPerMTok: number; cacheReadCostPerMTok: number; cacheWriteCostPerMTok: number; billingCurrency: string; status: string };
export type AiProfile = { id: number; profileCode: string; primaryModelId: number; effort: string | null; maxOutputTokens: number; timeoutSeconds: number;
  maxDataClass: string; status: string; fallbacks: { seqNo: number; modelId: number; onConditions: string }[] };
export type AiBudget = { id: number; periodMonth: string; costLimit: number; usedCost: number; reservedCost: number; softLimitPct: number; currency: string };
export type AiUsage = { periodMonth: string; feature: string; model: string; calls: number; tokensIn: number; tokensOut: number; cost: number };
export type AiDataPolicy = { id: number; dataClass: string; allowedResidency: string; piiHandling: string; contentLogging: string;
  conversationRetentionDays: number; note: string | null; status: string; createdAt: string; approvedAt: string | null };

const base = '/ai/admin';
const q = <T,>(key: string, path: string, params?: Record<string, string>) => ({
  queryKey: ['ai-admin', key, params], queryFn: ({ signal }: { signal: AbortSignal }) => http.get<T>(`${base}${path}`, params, signal) });
export const useAiSetting = () => useQuery(q<AiSetting>('settings', '/settings'));
export const useAiProviders = () => useQuery(q<AiProvider[]>('providers', '/providers'));
export const useAiModels = () => useQuery(q<AiModel[]>('models', '/models'));
export const useAiProfiles = () => useQuery(q<AiProfile[]>('profiles', '/profiles'));
export const useAiBudgets = () => useQuery(q<AiBudget[]>('budgets', '/budgets'));
export const useAiUsage = (periodMonth: string) => useQuery(q<AiUsage[]>('usage', '/usage', { periodMonth }));
export const useAiDataPolicies = () => useQuery(q<AiDataPolicy[]>('policies', '/data-policies'));

function useAiMutation<V>(fn: (v: V) => Promise<unknown>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => qc.invalidateQueries({ queryKey: ['ai-admin'] }) });
}
export const useSetAiEnabled = () => useAiMutation((v: { enabled: boolean; reason: string }) => http.put(`${base}/settings`, v));
export const useCreateAiProvider = () => useAiMutation((v: { providerCode: string; displayName: string; baseUrl: string | null; apiKeySecretName: string;
  dataResidency: string }) => http.post(`${base}/providers`, v));
export const useCreateAiModel = () => useAiMutation((v: Omit<AiModel, 'id' | 'status'>) => http.post(`${base}/models`, v));
export const useSetAiModelStatus = () => useAiMutation((v: { id: number; status: string }) => http.put(`${base}/models/${v.id}/status`, { status: v.status }));
export const useSaveAiProfile = () => useAiMutation((v: { profileCode: string; primaryModelId: number; effort: string | null; maxOutputTokens: number;
  timeoutSeconds: number; maxDataClass: string; fallbacks: { modelId: number; onConditions: string }[] }) => http.put(`${base}/profiles`, v));
export const useSetAiBudget = () => useAiMutation((v: { periodMonth: string; costLimit: number; softLimitPct: number; currency: string }) => http.put(`${base}/budgets`, v));
export const useCreateAiDataPolicy = () => useAiMutation((v: { dataClass: string; allowedResidency: string; piiHandling: string; contentLogging: string;
  conversationRetentionDays: number; note: string | null }) => http.post(`${base}/data-policies`, v));
export const useSubmitAiDataPolicy = () => useAiMutation((id: number) => http.post(`${base}/data-policies/${id}/submit`, {}));

/** Share of the monthly budget already used or reserved, in percent (0 when there is no limit). */
export const budgetUsedPct = (b: AiBudget) => (b.costLimit > 0 ? Math.round(((b.usedCost + b.reservedCost) / b.costLimit) * 1000) / 10 : 0);
/** Current month as yyyy-MM in Vietnam time. */
export const currentMonth = () => new Date().toLocaleDateString('sv-SE', { timeZone: 'Asia/Ho_Chi_Minh' }).slice(0, 7);
