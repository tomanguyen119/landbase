import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';

/** M20 system administration (ADR-045): legal entities, users, roles and assignments, business rules, approval workflows. */
export type LegalEntity = { id: number; legalEntityCode: string; legalName: string; shortName: string | null; taxCode: string | null; entityType: string;
  isDeveloper: boolean; status: string };
export type User = { id: number; userName: string; email: string; fullName: string; userType: string; isTenantAdmin: boolean; isLocked: boolean; mfaEnabled?: boolean;
  status: string; mustChangePassword: boolean; lastLoginAt: string | null };
export type Permission = { permissionCode: string; moduleCode: string; risk: string; requiresStepUp: boolean; allowedUserTypes: string; humanOnly: boolean;
  description: string | null };
export type Role = { id: number; roleCode: string; roleName: string; description: string | null; permissions: string[]; requiresMfa: boolean };
export type RoleAssignment = { id: number; userId: number; roleId: number; roleCode: string; scopeJson: string; validFrom: string | null;
  validTo: string | null; status: string; approvedBy: number | null; approvedAt: string | null };
export type RuleDefinition = { ruleCode: string; category: string; name: string; description: string; valueSchemaJson: string; allowedScopes: string;
  ownerModule: string; blockingWhenMissing: boolean };
export type RuleVersion = { id: number; ruleCode: string; scopeLegalEntityId: number | null; scopeProjectId: number | null; scopePropertyTypeId: number | null;
  scopeTransactionKind: string | null; valueJson: string; legalReference: string | null; versionNo: number; effectiveFrom: string; effectiveTo: string | null;
  status: string; createdBy: number | null; createdAt: string; submittedBy: number | null; approvedBy: number | null; changeNote: string | null };
export type WfStep = { id?: number; stepNo: number; stepName: string; approvalMode: string; approverType: string; approverRoleId: number | null;
  approverUserId: number | null; minAmount: number | null; slaHours: number | null; allowDelegate: boolean };
export type WfDefinition = { id: number; workflowCode: string; workflowName: string; documentType: string; variant: string | null;
  legalEntityId: number | null; minAmount: number | null; maxAmount: number | null; priority: number; versionNo: number; isActive: boolean; steps: WfStep[];
  /** ADR-129: the maker may approve their own document (optional, default false; never for rights / administration / security types). */
  allowSelfApproval?: boolean };
export type WfDocumentType = { code: string; name: string; moduleCode: string; approvePermission: string; variants: string[] | null; supportsReturn: boolean;
  /** ADR-129: false for document types that must always be approved by a second person. */
  selfApprovalPossible?: boolean };

const q = <T,>(key: unknown[], path: string, query?: Record<string, string | number | boolean | undefined>) =>
  ({ queryKey: ['admin', ...key], queryFn: ({ signal }: { signal: AbortSignal }) => http.get<T>(path, query, signal) });
export const useLegalEntities = () => useQuery(q<LegalEntity[]>(['les'], '/core/legal-entities'));
export const useUsers = () => useQuery(q<User[]>(['users'], '/core/users'));
/** ADR-096 (BQ-181): portal accounts for the periodic review – who created them and when they last signed in (longest idle first). */
export type PortalAccountReviewItem = { id: number; userName: string; fullName: string; userType: 'CUSTOMER' | 'AGENCY' | 'VENDOR'; partnerId: number | null;
  customerId: number | null; status: string; isLocked: boolean; createdAt: string; createdBy: number | null; createdByName: string | null;
  lastLoginAt: string | null; daysSinceLastLogin: number | null };
export const usePortalAccountReview = (enabled: boolean, userType?: string) =>
  useQuery({ ...q<PortalAccountReviewItem[]>(['users', 'portal-review', userType ?? ''], '/core/portal-users/review', userType ? { userType } : undefined), enabled });
export const usePermissions = () => useQuery({ ...q<Permission[]>(['perms'], '/core/permissions'), staleTime: 3600_000 });
export const useRoles = () => useQuery(q<Role[]>(['roles'], '/core/roles'));
export const useAssignments = (userId: number | null) =>
  useQuery({ ...q<RoleAssignment[]>(['assignments', userId], `/core/users/${userId}/role-assignments`), enabled: userId != null });
export const useRuleDefinitions = () => useQuery(q<RuleDefinition[]>(['ruleDefs'], '/core/rules/definitions'));
export const useRuleVersions = (ruleCode: string | null) =>
  useQuery({ ...q<RuleVersion[]>(['ruleVersions', ruleCode], '/core/rules/versions', { ruleCode: ruleCode ?? undefined }), enabled: !!ruleCode });
export const useRuleCoverage = (legalEntityId: number | undefined) =>
  useQuery(q<RuleDefinition[]>(['ruleCoverage', legalEntityId], '/core/rules/coverage', { legalEntityId }));
export type RulePreview = { ruleCode: string; versionId: number; versionNo: number; valueJson: string; specificity: number; reason: string;
  effectiveFrom: string; effectiveTo: string | null; legalReference: string | null };
export const usePreviewRule = () => useMutation({ mutationFn: (v: { ruleCode: string; legalEntityId: number | null; businessDate: string }) =>
  http.post<RulePreview>('/core/rules/evaluate-preview', v) });
export type RuleEvaluation = { id: number; ruleCode: string; versionId: number; entityType: string; entityId: number; contextJson: string; resultJson: string;
  evaluatedBy: number | null; createdAt: string };
/** Which rule versions were applied to a document (evidence trail, core.BusinessRuleEvaluation). */
export const RULE_ENTITY_TYPES = ['sal.Quotation', 'sal.Hold', 'sal.Deposit', 'sal.UnitSwap', 'crm.Customer', 'crm.Lead', 'crm.Consent', 'prop.PriceListVersion'] as const;
export const useRuleEvaluations = (entityType: string, entityId: number | null) =>
  useQuery({ ...q<RuleEvaluation[]>(['ruleEvals', entityType, entityId], '/core/rules/evaluations', { entityType, entityId: entityId ?? undefined }),
    enabled: !!entityType && entityId != null && entityId > 0 });
/** LD-060 Business Rule Engine: rule sets of extension points (rule codes BRE.*) must be simulated before they are submitted. */
export const isRuleSet = (ruleCode: string) => ruleCode.startsWith('BRE.');
export type RuleEngineAction = { type: 'ALLOW' | 'WARN' | 'REQUIRE_APPROVAL' | 'BLOCK'; code?: string | null; message?: string | null; workflowCode?: string | null };
export type RuleOutcome = { ruleCode: string; name: string | null; priority: number; conditionValue: boolean | null; action: RuleEngineAction;
  errorCode: string | null; errorMessage: string | null };
export type RuleSimulationCase = { source: 'INPUT' | 'RECORD'; sourceEvaluationId: number | null; inputs: Record<string, unknown>; action: RuleEngineAction;
  decidingRule: string | null; failClosed: boolean; rules: RuleOutcome[] };
export type RuleSimulationResult = { simulationId: number; versionId: number; extensionPoint: string; versionNo: number; status: string;
  action: RuleEngineAction; cases: RuleSimulationCase[] };
export const useSimulateRuleVersion = () => useMutation({ mutationFn: (v: { id: number; inputs: Record<string, unknown>[]; lastN?: number; businessDate?: string }) =>
  http.post<RuleSimulationResult>(`/core/rules/versions/${v.id}/simulate`, { inputs: v.inputs, lastN: v.lastN, businessDate: v.businessDate }) });
/** Sample input sets typed as JSON: one object or an array of objects; null when invalid. */
export function parseSimulationInputs(text: string): Record<string, unknown>[] | null {
  const t = text.trim();
  if (!t) return [];
  try {
    const v: unknown = JSON.parse(t);
    const list = Array.isArray(v) ? v : [v];
    return list.every((x) => x !== null && typeof x === 'object' && !Array.isArray(x)) ? (list as Record<string, unknown>[]) : null;
  } catch {
    return null;
  }
}
export const useWfDefinitions = () => useQuery(q<WfDefinition[]>(['wfDefs'], '/wf/definitions', { includeInactive: true }));
export const useWfDocumentTypes = () => useQuery(q<WfDocumentType[]>(['wfTypes'], '/wf/document-types'));

function useAdminMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => void qc.invalidateQueries({ queryKey: ['admin'] }) });
}
export const useCreateLegalEntity = () => useAdminMutation((v: { code: string; legalName: string; entityType: string; shortName?: string; taxCode?: string;
  isDeveloper: boolean }) => http.post<{ id: number }>('/core/legal-entities', v));
export const useCreateUser = () => useAdminMutation((v: { userName: string; email: string; fullName: string; phone?: string; initialPassword: string;
  legalEntityIds: number[]; defaultLegalEntityId: number | null }) => http.post<{ id: number }>('/core/users', v));
export const useResetPassword = () => useAdminMutation((v: { id: number; temporaryPassword: string }) =>
  http.post(`/core/users/${v.id}/password-reset`, { temporaryPassword: v.temporaryPassword }));
export const useResetMfa = () => useAdminMutation((id: number) => http.post(`/core/users/${id}/mfa-reset`, {}));
export const useLockUser = () => useAdminMutation((v: { id: number; locked: boolean }) => http.post(`/core/users/${v.id}/lock`, { locked: v.locked }));
export const useCreateRole = () => useAdminMutation((v: { code: string; name: string; description?: string; permissions: string[] }) =>
  http.post<{ id: number }>('/core/roles', v));
export const useUpdateRole = () => useAdminMutation((v: { id: number; name: string; description?: string; permissions: string[] }) =>
  http.put<{ id: number }>(`/core/roles/${v.id}`, { name: v.name, description: v.description, permissions: v.permissions }));
export const useRoleMfa = () => useAdminMutation((v: { id: number; requiresMfa: boolean }) =>
  http.put<{ id: number }>(`/core/roles/${v.id}/mfa-requirement`, { requiresMfa: v.requiresMfa }));
export const useAssignRole = () => useAdminMutation((v: { userId: number; roleId: number; scope: Scope; validFrom?: string }) =>
  http.post<{ id: number; status: string }>(`/core/users/${v.userId}/role-assignments`, { roleId: v.roleId, scope: v.scope, validFrom: v.validFrom || undefined }));
export const useCreateRuleVersion = () => useAdminMutation((v: { ruleCode: string; scopeLegalEntityId: number | null; value: unknown;
  legalReference: string; effectiveFrom: string; changeNote?: string }) => http.post<RuleVersion>('/core/rules/versions', v));
export const useRuleStep = () => useAdminMutation((v: { id: number; action: 'submit' | 'approve' | 'reject' | 'retire'; reason?: string }) =>
  http.post(`/core/rules/versions/${v.id}/${v.action}`, v.action === 'reject' ? { reason: v.reason } : v.action === 'approve' ? {} : undefined));
export const useCreateWf = () => useAdminMutation((v: Omit<WfDefinition, 'id' | 'versionNo' | 'isActive'>) => http.post('/wf/definitions', v));
export const useDeactivateWf = () => useAdminMutation((id: number) => http.post(`/wf/definitions/${id}/deactivate`));

/** ScopeJson v1 (05 §3.1): the whole tenant, or a list of legal entities. */
export type Scope = { v: 1; all: true } | { v: 1; legalEntityIds: number[] };
export function toScope(all: boolean, legalEntityIds: number[]): Scope {
  if (all) return { v: 1, all: true };
  const ids = [...new Set(legalEntityIds)];
  if (ids.length === 0) throw new Error('scope');
  return { v: 1, legalEntityIds: ids };
}

/** Parses the rule value typed by the user; null when it is not valid JSON (the server validates it against the rule's schema). */
export function parseRuleValue(text: string): unknown | null {
  try {
    const v: unknown = JSON.parse(text);
    return v !== null && typeof v === 'object' ? v : null;
  } catch {
    return null;
  }
}

/** Permissions grouped by module code, sorted, for the role editor. */
export function groupPermissions(perms: Permission[]): [string, Permission[]][] {
  const m = new Map<string, Permission[]>();
  for (const p of perms) m.set(p.moduleCode, [...(m.get(p.moduleCode) ?? []), p]);
  return [...m.entries()].sort(([a], [b]) => a.localeCompare(b))
    .map(([k, v]) => [k, v.sort((a, b) => a.permissionCode.localeCompare(b.permissionCode))]);
}

/** Actions a rule version offers in its status (maker–checker: approve / reject only while pending). */
export function ruleActions(status: string): ('submit' | 'approve' | 'reject' | 'retire')[] {
  return status === 'DRAFT' ? ['submit'] : status === 'PENDING_APPROVAL' ? ['approve', 'reject'] : status === 'APPROVED' || status === 'ACTIVE' ? ['retire'] : [];
}

// ------------------------------------------------------------------ tenant catalogues (ADR-082)
export type CatalogueType = { typeCode: string; ownerModule: string; name: string; description: string; allowCustomItems: boolean; allowChildren: boolean;
  allowColor: boolean; systemItemsLocked: boolean; itemCount: number; activeCount: number };
export type { CatalogueItem } from '../../platform/catalogue/catalogue';
export const useCatalogueTypes = () => useQuery(q<CatalogueType[]>(['catTypes'], '/core/catalogues/types'));
function useCatalogueMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => {
    void qc.invalidateQueries({ queryKey: ['admin', 'catTypes'] });
    void qc.invalidateQueries({ queryKey: ['catalogue'] });
  } });
}
export const useCreateCatalogueItem = () => useCatalogueMutation((v: { typeCode: string; code: string; label: string; sortOrder?: number; parentCode?: string;
  colorHex?: string }) => http.post<{ id: number }>(`/core/catalogues/${v.typeCode}/items`,
  { code: v.code, label: v.label, sortOrder: v.sortOrder, parentCode: v.parentCode, colorHex: v.colorHex }));
export const useUpdateCatalogueItem = () => useCatalogueMutation((v: { id: number; label: string; sortOrder: number; colorHex?: string; rowVersion: string }) =>
  http.put<{ id: number }>(`/core/catalogues/items/${v.id}`, { label: v.label, sortOrder: v.sortOrder, colorHex: v.colorHex, rowVersion: v.rowVersion }));
export const useSetCatalogueItemActive = () => useCatalogueMutation((v: { id: number; active: boolean }) =>
  http.post(`/core/catalogues/items/${v.id}/${v.active ? 'activate' : 'deactivate'}`, {}));
export const useDeleteCatalogueItem = () => useCatalogueMutation((id: number) => http.del(`/core/catalogues/items/${id}`));
