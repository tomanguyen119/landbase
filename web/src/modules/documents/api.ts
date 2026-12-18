import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

/** Document library (06 §3.4): readable classes only, versions append-only, downloads through short-lived signed links (audited). */
export type DocVersion = { versionNo: number; fileName: string; contentType: string; fileSize: number; sha256: string; scanStatus: string; changeNote: string | null;
  uploadedBy: number; createdAt: string };
export type Doc = { id: number; legalEntityId: number; title: string; category: string; confidentiality: string; description: string | null; currentVersionNo: number;
  status: string; createdAt: string; versions?: DocVersion[] | null };
export const DOC_CATEGORIES = ['LEGAL', 'CONTRACT', 'IDENTITY', 'PROPERTY', 'HANDOVER', 'TEMPLATE', 'FINANCE', 'EVIDENCE', 'OTHER'] as const;

export const useDocuments = (category: string, search: string, page: number) => {
  const le = useLegalEntityStore((s) => s.current);
  return useQuery({ queryKey: ['doc', 'list', le, category, search, page],
    queryFn: ({ signal }) => http.get<{ items: Doc[]; total: number; page: number; pageSize: number }>('/doc/documents',
      { category: category || undefined, search: search || undefined, page, pageSize: 50 }, signal) });
};
export const useDocument = (id: number | null) => useQuery({ queryKey: ['doc', 'one', id], enabled: !!id,
  queryFn: ({ signal }) => http.get<Doc>(`/doc/documents/${id}`, undefined, signal) });
export const useNewVersion = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id: number; file: File; changeNote: string }) => {
      const form = new FormData();
      form.set('file', v.file);
      form.set('changeNote', v.changeNote);
      return http.upload<Doc>(`/doc/documents/${v.id}/versions`, form);
    },
    onSuccess: () => qc.invalidateQueries({ queryKey: ['doc'] }),
  });
};

/** Asks for a signed link (valid a few minutes) and opens it; the server refuses classes the user may not read. */
export async function openDocument(id: number, version?: number) {
  const link = await http.get<{ url: string; expiresAt: string; versionNo: number }>(`/doc/documents/${id}/download-url`, version ? { version } : undefined);
  window.open(link.url, '_blank', 'noopener');
}

/** Human-readable file size. */
export function fileSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
}
