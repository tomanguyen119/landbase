import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../http/client';
import type { ModuleKey } from '../processes/types';
import type { BizEnterpriseType } from './navModules';

/** Enterprise business configuration API (ADR-112): /core/business-model. */

export type EnterpriseTypeDef = { code: BizEnterpriseType; name: string; description: string; required: ModuleKey[]; recommended: ModuleKey[];
  roles: string[]; gaps: string[] };
export type BusinessModuleDef = { key: ModuleKey; name: string; menuGroup: string; description: string; isCore: boolean; dependsOn: ModuleKey[];
  workflows: string[]; dashboards: string[]; reports: string[] };
export type RoleTemplateDef = { code: string; name: string; department: string };
export type BizCatalogue = { version: string; enterpriseTypes: EnterpriseTypeDef[]; modules: BusinessModuleDef[]; roleTemplates: RoleTemplateDef[] };

export type ModuleState = { key: ModuleKey; name: string; menuGroup: string; description: string; isCore: boolean; dependsOn: ModuleKey[]; enabled: boolean;
  reason: string | null; changedAt: string | null };
export type LegalEntityProfile = { legalEntityId: number; legalEntityCode: string; legalName: string; entityType: string; enterpriseTypes: BizEnterpriseType[] };
export type BizConfig = { versionNo: number; catalogueVersion: string; enterpriseTypes: BizEnterpriseType[]; primaryEnterpriseType: BizEnterpriseType | null;
  notes: string | null; setupCompletedAt: string | null; modules: ModuleState[]; legalEntityProfiles: LegalEntityProfile[] };

export type RecommendationLevel = 'CORE' | 'REQUIRED' | 'RECOMMENDED' | 'OPTIONAL';
export type RecommendedModule = { key: ModuleKey; name: string; menuGroup: string; level: RecommendationLevel; because: string[]; currentlyEnabled: boolean };
export type SuggestedRole = { code: string; name: string; department: string; existsInTenant: boolean; adminRoute: string };
export type SuggestedItem = { code: string; module: ModuleKey; adminRoute: string };
export type Recommendation = { catalogueVersion: string; enterpriseTypes: BizEnterpriseType[]; modules: RecommendedModule[]; menuGroups: string[];
  roles: SuggestedRole[]; workflows: SuggestedItem[]; dashboards: SuggestedItem[]; reports: SuggestedItem[]; gaps: string[] };
export type ApplyResult = { config: BizConfig; recommendation: Recommendation; enabled: ModuleKey[]; disabled: ModuleKey[] };

export type BizChangeType = 'PROFILE' | 'LEGAL_ENTITY_PROFILE' | 'MODULE' | 'APPLY_RECOMMENDATION';
export type BizChange = { versionNo: number; changeType: BizChangeType; scopeLegalEntityId: number | null; moduleKey: ModuleKey | null; before: unknown;
  after: unknown; reason: string; catalogueVersion: string; changedBy: number; changedByName: string | null; changedAt: string };
export type BizHistoryPage = { items: BizChange[]; page: number; pageSize: number; total: number };

const KEY = ['bizModel'] as const;

export const useBizCatalogue = () =>
  useQuery({ queryKey: [...KEY, 'catalogue'], queryFn: ({ signal }) => http.get<BizCatalogue>('/core/business-model/catalogue', undefined, signal),
    staleTime: Infinity });
/** Needs core.bizconfig.view: pass `enabled = false` for a viewer without it (the home's LD-055 KPI set). */
export const useBizConfig = (enabled = true) =>
  useQuery({ queryKey: [...KEY, 'config'], enabled, queryFn: ({ signal }) => http.get<BizConfig>('/core/business-model', undefined, signal) });
/** For the shell's menu filter: any internal user. */
export const useDisabledModules = () =>
  useQuery({ queryKey: [...KEY, 'modules'], staleTime: 5 * 60_000,
    queryFn: ({ signal }) => http.get<{ versionNo: number; disabledModules: ModuleKey[] }>('/core/business-model/modules', undefined, signal) });
export const useRecommendation = (types: readonly string[]) =>
  useQuery({ queryKey: [...KEY, 'recommendation', types.join(',')], enabled: types.length > 0,
    queryFn: ({ signal }) => http.get<Recommendation>('/core/business-model/recommendation', { types: types.join(',') }, signal) });
export const useBizHistory = (page: number, pageSize = 20) =>
  useQuery({ queryKey: [...KEY, 'history', page, pageSize],
    queryFn: ({ signal }) => http.get<BizHistoryPage>('/core/business-model/history', { page, pageSize }, signal) });

function useInvalidate() {
  const qc = useQueryClient();
  return () => void qc.invalidateQueries({ queryKey: KEY });
}

export function useSetProfile() {
  const done = useInvalidate();
  return useMutation({ onSuccess: done,
    mutationFn: (b: { enterpriseTypes: string[]; primaryEnterpriseType?: string; notes?: string; reason: string; expectedVersionNo: number }) =>
      http.put<BizConfig>('/core/business-model/profile', b) });
}
export function useSetLegalEntityProfile() {
  const done = useInvalidate();
  return useMutation({ onSuccess: done,
    mutationFn: ({ legalEntityId, ...b }: { legalEntityId: number; enterpriseTypes: string[]; reason: string; expectedVersionNo: number }) =>
      http.put<BizConfig>(`/core/business-model/legal-entities/${legalEntityId}/profile`, b) });
}
export function useSetModule() {
  const done = useInvalidate();
  return useMutation({ onSuccess: done,
    mutationFn: ({ key, ...b }: { key: string; enabled: boolean; reason: string; expectedVersionNo: number }) =>
      http.put<BizConfig>(`/core/business-model/modules/${key}`, b) });
}
export function useApplyRecommendation() {
  const done = useInvalidate();
  return useMutation({ onSuccess: done,
    mutationFn: (b: { enterpriseTypes: string[]; primaryEnterpriseType?: string; notes?: string; disableNotRecommended: boolean; reason: string;
      expectedVersionNo: number }) => http.post<ApplyResult>('/core/business-model/apply-recommendation', b) });
}
