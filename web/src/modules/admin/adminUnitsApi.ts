import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http, type BlobResult } from '../../platform/http/client';

/** Administrative units (ADR-093): sources of the national list and the import of the official file (preview → commit / discard). */
export type AdminUnitRelease = {
  id: number; releaseCode: string; sourceDocument: string; effectiveFrom: string; sourceUrl: string | null; sourceCommit: string | null; note: string | null;
  provinceCount: number; communeCount: number; changedUnitCount: number; loadedVia: 'SEED' | 'IMPORT'; importId: number | null; loadedAt: string;
  /** ADR-094 (BQ-204): the count checks of the import that produced it. */
  countCheck?: CountCheck | null;
};
/** ADR-094 (BQ-204): counts of the file against the decision and the list in force, by type. */
export type CountCheck = {
  expectedProvinceCount: number; provinceCount: number; provinceCountOk: boolean; expectedCommuneCount: number | null; communeCount: number;
  communeCountOk: boolean | null; currentProvinceCount: number; currentCommuneCount: number; passed: boolean;
  byType: { level: 'PROVINCE' | 'COMMUNE'; unitType: string; count: number; currentCount: number }[];
};
export type ImportError = { line: number; code: string; message: string };
export type AdminUnitImport = {
  id: number; fileName: string; fileSha256: string; sourceDocument: string; effectiveFrom: string; note: string | null; expectedProvinceCount: number;
  expectedCommuneCount: number | null; baseReleaseId: number | null; status: 'PREVIEWED' | 'COMMITTED' | 'DISCARDED'; totalRows: number;
  provinceCount: number; communeCount: number; errorCount: number; addedCount: number; changedCount: number; closedCount: number; unchangedCount: number;
  releaseId: number | null; createdBy: number | null; createdAt: string; committedBy: number | null; committedAt: string | null; discardedBy: number | null;
  discardedAt: string | null; errors?: ImportError[] | null; countCheck?: CountCheck | null;
};
export type ImportRow = {
  lineNumber: number; unitLevel: 'PROVINCE' | 'COMMUNE'; unitCode: string; unitName: string; fullName: string; unitType: string; parentCode: string | null;
  changeKind: 'ADDED' | 'CHANGED' | 'CLOSED' | 'UNCHANGED'; previousFullName: string | null; previousUnitType: string | null; previousParentCode: string | null;
};
export type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };
export type ImportInput = { file: File; sourceDocument: string; effectiveFrom: string; expectedProvinceCount: string; expectedCommuneCount: string; note: string };

const key = ['admin-units'] as const;

export function useReleases() {
  return useQuery({ queryKey: [...key, 'releases'], queryFn: ({ signal }) => http.get<AdminUnitRelease[]>('/core/admin-units/releases', undefined, signal) });
}
export function useImports(enabled: boolean) {
  return useQuery({ queryKey: [...key, 'imports'], queryFn: ({ signal }) => http.get<AdminUnitImport[]>('/core/admin-units/imports', undefined, signal), enabled });
}
export function useImport(id: number | null) {
  return useQuery({
    queryKey: [...key, 'import', id],
    queryFn: ({ signal }) => http.get<AdminUnitImport>(`/core/admin-units/imports/${id}`, undefined, signal),
    enabled: id !== null,
  });
}
export function useImportRows(id: number | null, changeKind: string, page: number) {
  return useQuery({
    queryKey: [...key, 'import-rows', id, changeKind, page],
    queryFn: ({ signal }) => http.get<Paged<ImportRow>>(`/core/admin-units/imports/${id}/rows`, { changeKind: changeKind || undefined, page }, signal),
    enabled: id !== null,
  });
}

/** Form fields of the upload; empty optional fields are left out. */
export function importForm(v: ImportInput): FormData {
  const form = new FormData();
  form.append('file', v.file);
  form.append('sourceDocument', v.sourceDocument.trim());
  form.append('effectiveFrom', v.effectiveFrom);
  if (v.expectedProvinceCount.trim()) form.append('expectedProvinceCount', v.expectedProvinceCount.trim());
  if (v.expectedCommuneCount.trim()) form.append('expectedCommuneCount', v.expectedCommuneCount.trim());
  if (v.note.trim()) form.append('note', v.note.trim());
  return form;
}

export function usePreviewImport() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: ImportInput) => http.upload<AdminUnitImport>('/core/admin-units/imports', importForm(v)),
    onSettled: () => qc.invalidateQueries({ queryKey: key }),
  });
}
export function useImportAction() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id: number; action: 'commit' | 'discard' }) => http.post<AdminUnitImport>(`/core/admin-units/imports/${v.id}/${v.action}`),
    onSettled: () => qc.invalidateQueries({ queryKey: key }),
  });
}

/** The units in force (import format) – to check, correct and import again. */
export async function exportUnits(): Promise<void> {
  const r = await http.raw<BlobResult>('/core/admin-units/export', { responseType: 'blob' });
  const url = URL.createObjectURL(r.blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = r.fileName ?? 'don-vi-hanh-chinh.csv';
  a.click();
  URL.revokeObjectURL(url);
}
