import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';

/** Dynamic formula engine (ADR-091): dictionary, formulas with approved versions, validation, simulator, snapshots. */
export type FormulaDataType = 'DECIMAL' | 'INTEGER' | 'DATE' | 'BOOLEAN' | 'STRING';
export type VersionStatus = 'DRAFT' | 'PENDING' | 'APPROVED' | 'EXPIRED';

export type FormulaDiagnostic = { code: string; message: string; position: number; length: number };
export type FormulaFunction = { name: string; minArgs: number; maxArgs: number; signature: string; description: string };
export type SystemField = { key: string; entityType: string; label: string; dataType: FormulaDataType; unit: string | null; ownerModule: string };
export type FormulaSample = { code: string; name: string; groupCode: string; resultType: FormulaDataType; unit: string | null; expression: string; note: string;
  variables: Array<{ code: string; name: string; dataType: FormulaDataType; unit: string | null; systemFieldKey: string | null }> };

export type FormulaCatalog = {
  groups: Array<{ code: string; name: string }>;
  dataTypes: FormulaDataType[];
  roundingModes: string[];
  functions: FormulaFunction[];
  operators: string[];
  builtInVariables: Array<{ code: string; dataType: FormulaDataType; name: string }>;
  systemFields: SystemField[];
  limits: { maxLength: number; maxNodes: number; maxDepth: number; maxCallDepth: number; maxSteps: number; timeoutMs: number };
  samples: FormulaSample[];
  sampleDisclaimer: string;
};

export type FormulaVariable = {
  id: number; code: string; name: string; description: string | null; dataType: FormulaDataType; unit: string | null; sourceType: 'INPUT' | 'SYSTEM';
  systemFieldKey: string | null; defaultValue: string | null; allowedValues: string[] | null; isRequired: boolean; accessPermission: string | null;
  isActive: boolean; rowVersion: string;
};

export type FormulaListItem = {
  id: number; code: string; name: string; groupCode: string; resultType: FormulaDataType; unit: string | null; isActive: boolean; latestVersionNo: number;
  currentVersionNo: number | null; draftCount: number; pendingCount: number; updatedAt: string | null;
};

export type FormulaVersion = {
  id: number; formulaId: number; formulaCode: string; groupCode: string; resultType: FormulaDataType; versionNo: number; expression: string;
  conditionExpression: string | null; scopeLegalEntityId: number | null; scopeProjectId: number | null; effectiveFrom: string; effectiveTo: string | null;
  resultDecimals: number | null; roundingMode: string; legalBasis: string | null; changeNote: string | null; variables: string[]; references: string[];
  sourceVersionId: number | null; status: VersionStatus; createdBy: number | null; createdAt: string; submittedBy: number | null; submittedAt: string | null;
  approvedBy: number | null; approvedAt: string | null; expiredBy: number | null; expiredAt: string | null; returnNote: string | null; rowVersion: string;
  /** ADR-094 (BQ-202): why it was retired. */
  expireReason?: string | null;
};

export type FormulaDetail = {
  id: number; code: string; name: string; groupCode: string; description: string | null; resultType: FormulaDataType; unit: string | null; isActive: boolean;
  latestVersionNo: number; rowVersion: string; versions: FormulaVersion[];
};

export type ValidateResult = { ok: boolean; expressionType: FormulaDataType | null; expressionErrors: FormulaDiagnostic[]; conditionErrors: FormulaDiagnostic[];
  variables: string[]; formulas: string[] };

export type TraceStep = { depth: number; formulaCode: string; position: number; length: number; text: string; kind: string; type: string; value: string | null };
export type StoredInput = { type: FormulaDataType; value: string | null; origin: string };

export type SimulationResult = {
  ok: boolean; formulaCode: string | null; versionId: number | null; versionNo: number | null; versionStatus: string | null; resultType: string | null;
  value: string | null; applies: boolean | null; inputs: Record<string, StoredInput> | null; trace: TraceStep[]; traceTruncated: boolean; steps: number;
  errorCode: string | null; errorMessage: string | null; errorDetails: Record<string, string[]> | null;
};
export type CompareResult = { a: SimulationResult; b: SimulationResult; sameValue: boolean; difference: number | null };
export type EdgeCase = { scenario: string; variable: string | null; asOf: string; inEffect: boolean | null; ok: boolean; value: string | null;
  errorCode: string | null; errorMessage: string | null };
export type SnapshotItem = { id: number; formulaCode: string; versionId: number; versionNo: number; asOfDate: string; resultType: string;
  resultValue: string | null; sourceType: string; sourceId: number; evaluatedBy: number | null; createdAt: string };
export type ReplayResult = { snapshotId: number; storedValue: string | null; replayedValue: string | null; identical: boolean; trace: TraceStep[];
  errorCode: string | null; errorMessage: string | null };

export type SimulationInput = { asOf?: string; legalEntityId?: number | null; projectId?: number | null; inputs: Record<string, InputValue>;
  entityRefs?: Record<string, number> };
export type InputValue = string | boolean | null;

const base = '/core/formulas';
const key = ['admin', 'formulas'] as const;

export const useFormulaCatalog = () =>
  useQuery({ queryKey: [...key, 'catalog'], queryFn: ({ signal }) => http.get<FormulaCatalog>(`${base}/catalog`, undefined, signal), staleTime: 5 * 60_000 });
export const useFormulaVariables = (includeInactive = true) =>
  useQuery({ queryKey: [...key, 'variables', includeInactive], queryFn: ({ signal }) => http.get<FormulaVariable[]>(`${base}/variables`, { includeInactive }, signal) });
export const useFormulas = (group: string, search: string) =>
  useQuery({ queryKey: [...key, 'list', group, search], queryFn: ({ signal }) => http.get<FormulaListItem[]>(base, { group, search }, signal) });
export const useFormula = (id: number | null) =>
  useQuery({ queryKey: [...key, 'detail', id], enabled: id !== null, queryFn: ({ signal }) => http.get<FormulaDetail>(`${base}/${id}`, undefined, signal) });
export const useSnapshots = (formulaCode: string) =>
  useQuery({ queryKey: [...key, 'snapshots', formulaCode], queryFn: ({ signal }) => http.get<SnapshotItem[]>(`${base}/snapshots`, { formulaCode, take: 50 }, signal) });

/** Every change invalidates the whole formula cache (lists, details, versions, dictionary). */
function useFormulaMutation<V, R>(fn: (v: V) => Promise<R>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSettled: () => void qc.invalidateQueries({ queryKey: key }) });
}

export const useSaveVariable = () => useFormulaMutation((v: { id: number | null; body: Record<string, unknown> }) =>
  v.id === null ? http.post<FormulaVariable>(`${base}/variables`, v.body) : http.put<FormulaVariable>(`${base}/variables/${v.id}`, v.body));
export const useSetVariableActive = () => useFormulaMutation((v: { id: number; active: boolean }) =>
  http.post<FormulaVariable>(`${base}/variables/${v.id}/${v.active ? 'activate' : 'deactivate'}`));
export const useSaveFormula = () => useFormulaMutation((v: { id: number | null; body: Record<string, unknown> }) =>
  v.id === null ? http.post<FormulaDetail>(base, v.body) : http.put<FormulaDetail>(`${base}/${v.id}`, v.body));
export const useSaveVersion = () => useFormulaMutation((v: { formulaId: number; versionId: number | null; body: Record<string, unknown> }) =>
  v.versionId === null ? http.post<FormulaVersion>(`${base}/${v.formulaId}/versions`, v.body) : http.put<FormulaVersion>(`${base}/versions/${v.versionId}`, v.body));
export const useDeleteDraft = () => useFormulaMutation((id: number) => http.del<unknown>(`${base}/versions/${id}`));
/** ADR-092: a draft is confirmed by its author (no approval); 'expire' ends a confirmed version; 'rollback' copies one into a new draft. */
export type VersionAction = 'confirm' | 'expire' | 'rollback';
export const useVersionAction = () => useFormulaMutation((v: { id: number; action: VersionAction; body?: Record<string, unknown> }) =>
  http.post<FormulaVersion>(`${base}/versions/${v.id}/${v.action}`, v.body));
export const useCopySample = () => useFormulaMutation((v: { code: string; formulaCode: string; effectiveFrom?: string }) =>
  http.post<FormulaDetail>(`${base}/samples/${encodeURIComponent(v.code)}/copy`, { formulaCode: v.formulaCode, effectiveFrom: v.effectiveFrom || null }));

export const validateFormula = (body: { formulaCode?: string; expression: string; conditionExpression?: string | null; resultType?: string;
  resultDecimals?: number | null; roundingMode?: string }) => http.post<ValidateResult>(`${base}/validate`, body);
export const simulate = (body: SimulationInput & { versionId?: number; formulaCode?: string }) => http.post<SimulationResult>(`${base}/simulate`, body);
export const compareVersions = (body: SimulationInput & { versionIdA: number; versionIdB: number }) => http.post<CompareResult>(`${base}/compare`, body);
export const edgeCases = (body: SimulationInput & { versionId: number }) => http.post<EdgeCase[]>(`${base}/edge-cases`, body);
export const replaySnapshot = (id: number) => http.post<ReplayResult>(`${base}/snapshots/${id}/replay`);

// ---------------------------------------------------------------------------------------------------------------- pure helpers (tested)

/**
 * Inserts a palette token (variable, function, operator) at the caret of the expression editor, replacing the selection and adding a space
 * on either side when the token would otherwise run into a word. Functions are inserted as "NAME(" with the caret inside the parenthesis.
 */
export function insertToken(text: string, start: number, end: number, token: string): { text: string; caret: number } {
  const s = Math.max(0, Math.min(start, text.length));
  const e = Math.max(s, Math.min(end, text.length));
  const before = text.slice(0, s);
  const after = text.slice(e);
  const pre = before.length > 0 && !/[\s(]$/.test(before) && !/^[\s),]/.test(token) ? ' ' : '';
  const post = after.length > 0 && !/^[\s),]/.test(after) && !/[\s(]$/.test(token) ? ' ' : '';
  const next = before + pre + token + post + after;
  return { text: next, caret: (before + pre + token).length };
}

/** Text of a function as it is inserted from the palette: "ROUND(" for ROUND, "FORMULA(\"\")" with the caret between the quotes. */
export function functionToken(name: string): { token: string; back: number } {
  return name === 'FORMULA' ? { token: 'FORMULA("")', back: 2 } : { token: `${name}(`, back: 0 };
}

export type Segment = { text: string; error: FormulaDiagnostic | null };

/**
 * Splits the expression into plain and erroneous runs for the inline error highlight. Positions come from the server's parser (0-based UTF-16
 * offsets – the same as JavaScript strings). A zero-length error (end of text, missing operand) highlights the next character or, at the end,
 * a placeholder space. Overlapping errors keep the first.
 */
export function highlight(text: string, errors: readonly FormulaDiagnostic[]): Segment[] {
  const marks = [...errors]
    .map((d) => {
      const from = Math.max(0, Math.min(d.position, text.length));
      return { from, to: Math.min(text.length, from + Math.max(1, d.length)), d };
    })
    .sort((a, b) => a.from - b.from);
  const out: Segment[] = [];
  let at = 0;
  for (const m of marks) {
    if (m.from < at) continue;
    if (m.from > at) out.push({ text: text.slice(at, m.from), error: null });
    out.push({ text: m.to > m.from ? text.slice(m.from, m.to) : ' ', error: m.d });
    at = Math.max(at, m.to);
  }
  if (at < text.length) out.push({ text: text.slice(at), error: null });
  return out;
}

/** Line and column (1-based) of an error position, for the error list under the editor. */
export function lineColumn(text: string, position: number): { line: number; column: number } {
  const head = text.slice(0, Math.max(0, Math.min(position, text.length)));
  const lines = head.split('\n');
  return { line: lines.length, column: lines[lines.length - 1]!.length + 1 };
}

/**
 * Simulator form value → request value. Numbers are sent as text so the server reads them as exact decimals (no binary floating point);
 * a blank field is "missing" (null) so the edge-case checks can show what a missing input does.
 */
export function toInputValue(raw: string, type: FormulaDataType): InputValue {
  const v = raw.trim();
  if (v === '') return null;
  if (type === 'BOOLEAN') return v === 'true' ? true : v === 'false' ? false : v;
  if (type === 'DECIMAL' || type === 'INTEGER') return v.replace(/\s/g, '').replace(/,(?=\d{3}(\D|$))/g, '');
  return v;
}

export function toInputs(values: Record<string, string>, variables: readonly Pick<FormulaVariable, 'code' | 'dataType'>[]): Record<string, InputValue> {
  const out: Record<string, InputValue> = {};
  for (const v of variables) if (values[v.code] !== undefined && values[v.code]!.trim() !== '') out[v.code] = toInputValue(values[v.code]!, v.dataType);
  return out;
}

/** Exact decimal text with digit grouping for display ("240000000.0" → "240.000.000,0"); non-numbers are returned as they are. */
export function formatValue(value: string | null, type: string | null): string {
  if (value === null) return '—';
  if ((type === 'DECIMAL' || type === 'INTEGER') && /^-?\d+(\.\d+)?$/.test(value)) {
    const [int, frac] = value.split('.');
    const neg = int!.startsWith('-');
    const digits = neg ? int!.slice(1) : int!;
    const grouped = digits.replace(/\B(?=(\d{3})+(?!\d))/g, '.');
    return `${neg ? '-' : ''}${grouped}${frac !== undefined ? `,${frac}` : ''}`;
  }
  return value;
}

/** Version request body from the editor form. Empty optional texts are sent as null. */
export type VersionDraft = { expression: string; conditionExpression: string; effectiveFrom: string; effectiveTo: string; resultDecimals: string;
  roundingMode: string; scopeLegalEntityId: string; scopeProjectId: string; legalBasis: string; changeNote: string };

export const emptyVersionDraft = (today: string): VersionDraft => ({ expression: '', conditionExpression: '', effectiveFrom: today, effectiveTo: '',
  resultDecimals: '', roundingMode: 'UP', scopeLegalEntityId: '', scopeProjectId: '', legalBasis: '', changeNote: '' });

export const versionToDraft = (v: FormulaVersion): VersionDraft => ({ expression: v.expression, conditionExpression: v.conditionExpression ?? '',
  effectiveFrom: v.effectiveFrom, effectiveTo: v.effectiveTo ?? '', resultDecimals: v.resultDecimals === null ? '' : String(v.resultDecimals),
  roundingMode: v.roundingMode, scopeLegalEntityId: v.scopeLegalEntityId === null ? '' : String(v.scopeLegalEntityId),
  scopeProjectId: v.scopeProjectId === null ? '' : String(v.scopeProjectId), legalBasis: v.legalBasis ?? '', changeNote: v.changeNote ?? '' });

export function versionBody(d: VersionDraft, rowVersion?: string): Record<string, unknown> {
  const text = (s: string) => (s.trim() === '' ? null : s.trim());
  const int = (s: string) => (s.trim() === '' || !Number.isInteger(Number(s.trim())) ? null : Number(s.trim()));
  return {
    expression: d.expression, conditionExpression: text(d.conditionExpression), effectiveFrom: d.effectiveFrom || null, effectiveTo: text(d.effectiveTo),
    resultDecimals: int(d.resultDecimals), roundingMode: d.roundingMode, scopeLegalEntityId: int(d.scopeLegalEntityId), scopeProjectId: int(d.scopeProjectId),
    legalBasis: text(d.legalBasis), changeNote: text(d.changeNote), ...(rowVersion ? { rowVersion } : {}),
  };
}
