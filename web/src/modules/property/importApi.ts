import { useMutation, useQueryClient } from '@tanstack/react-query';
import { http, type BlobResult } from '../../platform/http/client';

/** ADR-103: bulk import of new properties of one project (prop.property.import). Preview stores nothing; commit is all or nothing. */
export type PropertyImportRow = { line: number; propertyCode: string | null; subdivisionCode: string | null; typeCode: string | null; floorNo: string | null;
  unitNo: string | null; netAreaM2: number | null; grossAreaM2: number | null; landAreaM2: number | null; priceAreaBasis: string | null; errors: string[] };
export type PropertyImportResult = { projectId: number; totalRows: number; validRows: number; errorRows: number; fileErrors: string[];
  rows: PropertyImportRow[]; createdIds: number[] };

const form = (projectId: number, file: File) => {
  const f = new FormData();
  f.append('projectId', String(projectId));
  f.append('file', file);
  return f;
};

/** Commit is allowed only after a preview of the same file without any error. */
export const canCommit = (r: PropertyImportResult | undefined) => !!r && r.fileErrors.length === 0 && r.errorRows === 0 && r.validRows > 0;

export function usePropertyImport() {
  const qc = useQueryClient();
  const preview = useMutation({ mutationFn: (v: { projectId: number; file: File }) =>
    http.upload<PropertyImportResult>('/prop/properties/imports/preview', form(v.projectId, v.file)) });
  const commit = useMutation({
    mutationFn: (v: { projectId: number; file: File }) => http.upload<PropertyImportResult>('/prop/properties/imports/commit', form(v.projectId, v.file)),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['prop'] }),
  });
  return { preview, commit };
}

export async function downloadImportTemplate(): Promise<void> {
  const r = await http.raw<BlobResult>('/prop/properties/imports/template', { responseType: 'blob' });
  const url = URL.createObjectURL(r.blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = r.fileName ?? 'mau-nhap-san-pham.csv';
  a.click();
  URL.revokeObjectURL(url);
}
