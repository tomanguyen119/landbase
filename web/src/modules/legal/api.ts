import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type ProjectOption = { id: number; projectCode: string; projectName: string };
export type SubdivisionOption = { id: number; subdivisionCode: string; subdivisionName: string; salesGateLevel: string };

export type DocType = { id: number; typeCode: string; typeName: string; category: string; hasExpiry: boolean; status: string; rowVersion: string };
export type LegalDocument = {
  id: number; legalEntityId: number; projectId: number; subdivisionId: number | null; typeId: number; typeCode: string; typeName: string; category: string;
  documentNo: string; issuedBy: string; issuedDate: string; effectiveFrom: string | null; expiryDate: string | null; summary: string | null;
  documentId: number | null; status: string; verifiedBy: number | null; verifiedAt: string | null; supersededById: number | null; createdBy: number | null;
  createdAt: string; isExpired: boolean; daysToExpiry: number | null; masked: boolean; rowVersion: string;
};
export type LegalDocumentInput = {
  projectId: number | null; subdivisionId: number | null; typeId: number | null; documentNo: string; issuedBy: string; issuedDate: string | null;
  effectiveFrom: string | null; expiryDate: string | null; summary: string | null; documentId: number | null; rowVersion?: string;
};
export type GateGap = { gateLevel: string; requirementCode: string; reason: string };
export type GateCheck = {
  id: number; gateLevel: string; requirementCode: string; requirementName: string; required: boolean; status: string; legalDocumentId: number | null;
  documentNo: string | null; documentStatus: string | null; documentExpiryDate: string | null; preparedBy: number | null; preparedAt: string | null;
  confirmedBy: number | null; confirmedAt: string | null; note: string | null; problem: string | null; rowVersion: string;
  /** ADR-115: LEGAL_MANDATORY | INTERNAL (null when the rule no longer lists the item). */
  requirementKind?: string | null; notApplicableAllowed?: boolean;
};
export type GateDecision = {
  id: number; projectId: number; subdivisionId: number; fromLevel: string; toLevel: string; status: string; ruleVersionId: number | null; reason: string;
  createdBy: number | null; createdAt: string; decidedBy: number | null; decidedAt: string | null; decisionComment: string | null;
};
export type SalesGateView = {
  subdivisionId: number; projectId: number; subdivisionCode: string; subdivisionName: string; currentLevel: string; ruleConfigured: boolean;
  ruleVersionId: number | null; ruleProblem: string | null; readyLevel: string; levels: { level: string; ready: boolean; gaps: GateGap[] }[];
  requirements: { gateLevel: string; code: string; name: string; checkId: number | null; kind?: string; allowNotApplicable?: boolean;
    projectTypes?: string[] | null }[];
  checks: GateCheck[]; pendingDecision: GateDecision | null;
  decisions: GateDecision[]; warnings: string[];
  /** ADR-115: the approved level capped by what today's dossier supports. */
  effectiveLevel?: string | null; projectType?: string | null;
};

/** ADR-115 legal risk dashboard (lgl.risk.view). */
export type LegalRiskItem = { severity: 'H' | 'M' | 'L'; code: string; projectId: number; subdivisionId: number | null; legalDocumentId: number | null; message: string };
export type ProjectLegalRisk = {
  projectId: number; projectCode: string | null; projectName: string | null; draft: number; verified: number; expiringSoon: number; lapsed: number;
  revoked: number; gatesOpen: number; gatesAboveDossier: number; pendingDecisions: number; riskLevel: 'H' | 'M' | 'L' | 'OK';
};
export type LegalRiskDashboard = { asOf: string; withinDays: number; high: number; medium: number; low: number; projects: ProjectLegalRisk[]; items: LegalRiskItem[] };

/** Not-applicable is offered only when the rule allows it for the item (internal steps, or a legal item explicitly marked waivable). */
export const canMarkNotApplicable = (c: Pick<GateCheck, 'requirementKind' | 'notApplicableAllowed'>) =>
  c.requirementKind !== 'LEGAL_MANDATORY' || c.notApplicableAllowed === true;

export function useLegalRiskDashboard(projectId: number | null, withinDays: number) {
  const le = useLe();
  return useQuery({
    queryKey: ['lgl', 'risk', le, projectId, withinDays],
    queryFn: ({ signal }) => http.get<LegalRiskDashboard>('/lgl/risk-dashboard', { projectId: projectId ?? undefined, withinDays }, signal),
  });
}

/** Gate levels in order (02 §4). CLOSED is "not selling"; each level includes the requirements of the ones below. */
export const GATE_LEVELS = ['CLOSED', 'HOLD', 'DEPOSIT', 'CONTRACT'] as const;

const useLe = () => useLegalEntityStore((s) => s.current);

// Projects and subdivisions are read through the prj API (08 §8.1: a module never imports another module's code).
export function useProjectOptions() {
  const le = useLe();
  return useQuery({
    queryKey: ['lgl', 'project-options', le],
    queryFn: ({ signal }) => http.get<Paged<ProjectOption>>('/prj/projects', { pageSize: 200 }, signal).then((r) => r.items),
    staleTime: 60_000,
  });
}

export function useSubdivisionOptions(projectId: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['lgl', 'subdivision-options', le, projectId],
    queryFn: ({ signal }) => http.get<SubdivisionOption[]>(`/prj/projects/${projectId}/subdivisions`, undefined, signal),
    enabled: projectId !== null,
  });
}

export function useDocTypes() {
  const le = useLe();
  return useQuery({ queryKey: ['lgl', 'doc-types', le], queryFn: ({ signal }) => http.get<DocType[]>('/lgl/document-types', undefined, signal), staleTime: 60_000 });
}

export function useLegalDocuments(params: Record<string, string | number | undefined>, enabled = true) {
  const le = useLe();
  return useQuery({
    queryKey: ['lgl', 'documents', le, params],
    queryFn: ({ signal }) => http.get<Paged<LegalDocument>>('/lgl/legal-documents', params, signal),
    enabled,
  });
}

export function useSaveLegalDocument() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id?: number; body: LegalDocumentInput }) =>
      v.id ? http.put<LegalDocument>(`/lgl/legal-documents/${v.id}`, v.body) : http.post<LegalDocument>('/lgl/legal-documents', v.body),
    onSettled: () => qc.invalidateQueries({ queryKey: ['lgl'] }),
  });
}

/** verify / revoke / supersede (06 §3.6). Verification needs a second person and step-up is handled by the http client. */
export function useLegalDocumentAction() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id: number; action: 'verify' | 'revoke' | 'supersede'; reason?: string; rowVersion: string; supersededById?: number }) =>
      http.post<LegalDocument>(`/lgl/legal-documents/${v.id}/${v.action}`, { reason: v.reason, rowVersion: v.rowVersion, supersededById: v.supersededById }),
    onSettled: () => qc.invalidateQueries({ queryKey: ['lgl'] }),
  });
}

export function useSalesGate(subdivisionId: number | null) {
  const le = useLe();
  return useQuery({
    queryKey: ['lgl', 'gate', le, subdivisionId],
    queryFn: ({ signal }) => http.get<SalesGateView>(`/lgl/subdivisions/${subdivisionId}/sales-gate`, undefined, signal),
    enabled: subdivisionId !== null,
  });
}

function useGateMutation<V>(fn: (v: V) => Promise<unknown>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSettled: () => qc.invalidateQueries({ queryKey: ['lgl'] }) });
}

export const useSyncGate = () => useGateMutation((sid: number) => http.post<SalesGateView>(`/lgl/subdivisions/${sid}/sales-gate/sync`));
export const usePrepareCheck = () =>
  useGateMutation((v: { id: number; status: string; legalDocumentId: number | null; note: string | null; rowVersion: string }) =>
    http.post<GateCheck>(`/lgl/sales-gate-checks/${v.id}/prepare`, { status: v.status, legalDocumentId: v.legalDocumentId, note: v.note, rowVersion: v.rowVersion }));
export const useConfirmCheck = () =>
  useGateMutation((v: { id: number; rowVersion: string }) => http.post<GateCheck>(`/lgl/sales-gate-checks/${v.id}/confirm`, { rowVersion: v.rowVersion }));
export const useSubmitGateDecision = () =>
  useGateMutation((v: { subdivisionId: number; toLevel: string; reason: string }) => http.post<GateDecision>('/lgl/sales-gate-decisions', v));
export const useCancelGateDecision = () =>
  useGateMutation((v: { id: number; reason: string }) => http.post<GateDecision>(`/lgl/sales-gate-decisions/${v.id}/cancel`, { reason: v.reason }));

/** ADR-104: legal document type catalogue (lgl.doctype.manage). Deactivating is an edit to status INACTIVE: existing documents keep the type. */
export const DOC_TYPE_CATEGORIES = ['INVESTMENT', 'LAND', 'PLANNING', 'CONSTRUCTION', 'ENVIRONMENT', 'FIRE', 'SALES_ELIGIBILITY', 'GUARANTEE', 'CERTIFICATE', 'OTHER'] as const;
export type DocTypeInput = { typeCode: string; typeName: string; category: string; hasExpiry: boolean; status: 'ACTIVE' | 'INACTIVE'; rowVersion?: string };
export function useSaveDocType() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id?: number; body: DocTypeInput }) =>
      v.id ? http.put<DocType>(`/lgl/document-types/${v.id}`, v.body) : http.post<DocType>('/lgl/document-types', v.body),
    onSettled: () => qc.invalidateQueries({ queryKey: ['lgl', 'doc-types'] }),
  });
}
/** The body that flips a type between ACTIVE and INACTIVE, every other field unchanged. */
export const toggledDocType = (x: DocType): DocTypeInput => ({ typeCode: x.typeCode, typeName: x.typeName, category: x.category, hasExpiry: x.hasExpiry,
  status: x.status === 'ACTIVE' ? 'INACTIVE' : 'ACTIVE', rowVersion: x.rowVersion });
